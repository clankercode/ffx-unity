// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B431, ability-unlearn): the Ability Curator's rules, typed edit and kept-unlearned set.

//! Unlearning and re-learning the party's abilities in the running game's save block (`MsGetSaveCommand` /
//! `MsSetSaveCommand` bits). Every rule is a class check over the game's own data:
//!
//! - **Game state** ([`gate`]): never in battle or with a battle pending, never while the sphere grid is open, never
//!   while the save machine or the save screen holds the block, never during a room change, never in a cutscene or
//!   with the menu locked, and never in another game menu. Allowed with no game menu open, and on Triangle ›
//!   Abilities while its list waits for input (the page's own list state, `TkMenuCtrlAbility` state 4).
//! - **Whose and which** ([`REFUSE_OWNER`], [`REFUSE_NOT_LISTED`]): only party members 0..6 (the characters the
//!   Abilities page shows), and only a command in one of the page's four lists (`st_number.bin` kinds `0x40`,
//!   `0x41`, `0x44`, `0x45`, sub 0, as `MenuAbility_RefreshList` reads them). That leaves out what the story and the
//!   battle menu need (Attack, Item, Defend, Swap, Escape: in no list), each character's fixed command (sub
//!   `0x48`), the Overdrive techniques and Ronso Rages (their own lists), and every aeon's command (aeons are not
//!   party members). Overdrive *modes* are not commands at all (`ply_save` `+0x38` and its counters), so they cannot
//!   be touched.
//! - **Overdrives** ([`REFUSE_OVERDRIVE`]): a command whose record has an Overdrive cost (`command.bin` `+0x26`).
//! - **Kimahri's starting Ronso Rages** ([`REFUSE_STARTING_RAGE`]): `0x3068` and `0x3069`, as in the save editor.
//! - **Starting abilities** ([`REFUSE_STARTING`]): a bit set in the character's kernel `ply_save.bin` record
//!   (`+0x3e`, the learned words a new game starts with): the tutorials and the first battles count on them.
//! - **The last learned ability in its tab** ([`REFUSE_LAST_IN_TAB`]): no page list loses its last learned command.
//!
//! The Sphere Grid node that taught an ability is not touched: only the learned bit changes, so the node stays
//! activated. The game gives the bit back: `MsSetSaveParam` ORs each member's grid totals (`g_BtlAbilityMap`
//! `+0x10`) into the learned words after a load, leaving the sphere grid, equipping, customising and party changes.
//! So the curator keeps a list of what was unlearned ([`set_keep`], pushed by the mod) and clears those bits again
//! at the next frame boundary the [`gate`] allows ([`observe`]); never in battle.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, OnceLock, PoisonError};

use serde_json::{Value, json};

use crate::battle::Source;
use crate::save_editor::{
    CTRL_WORKS, MENU_ENABLED_GLOBAL, PARTY_MEMBERS, PLY_SAVE, PLY_SAVE_SIZE, SAVE_DATA_BASE, SAVE_MACHINE_STATE,
    SAVE_SCREEN_IS_SAVE, SAVE_SCREEN_STATE, SHARED_COMMANDS_OFFSET, SPHERE_GRID_RUNNING, is_starting_ronso_rage,
    no_game_map,
};

/// The characters whose abilities can be curated: the party members the Abilities page shows (Tidus to Rikku).
pub const PARTY: u8 = PARTY_MEMBERS;
const COMMAND_FIRST: u16 = 0x3000;
const COMMAND_LAST: u16 = 0x3fff;
/// Commands from here live in `g_SaveSharedCommands` (one bit for everyone).
pub const SHARED_FIRST: u16 = 0x3060;
/// The status record that ends the command lists.
const STATUS_END: u8 = 0xff;
const MAX_STATUS_RECORDS: usize = 0x200;
/// The Abilities page's four lists (`MenuAbility_RefreshList`): skills, special, black magic, white magic.
pub const PAGE_KINDS: [u8; 4] = [0x40, 0x41, 0x44, 0x45];
/// The most commands one character's kept-unlearned list may hold (the page lists hold 85).
pub const MAX_KEPT: usize = 128;

/// `g_TkMenuSlots` slot 2 (`g_TkMenuAbilityRecord`); its `+0x1c` is `TkMenuCtrlAbility`'s state.
const MENU_SLOT_ABILITY: u32 = 0x0184_0888 + 8;
const CTRL_LIST: u32 = 4;
/// `g_TkMenuItemList`'s row count and `g_TkMenuItemWindow`.
const MENU_ITEM_ROWS: u32 = 0x0186_a38c;
const ITEM_WINDOW: u32 = 0x0186_a394;

/// `MsSetSaveCommand(chr, id, on)` (`0x00785c50`): the game's own learn/forget.
pub const MS_SET_SAVE_COMMAND: u32 = 0x0078_5c50;
/// `MenuAbility_RefreshList(chr)` (`0x008c6800`): rebuilds the Abilities page's list.
pub const MENU_ABILITY_REFRESH_LIST: u32 = 0x008c_6800;
/// `MenuItem_RefreshHelp_008c7650(window)` (`0x008c7650`): the list window's help line.
pub const MENU_ITEM_REFRESH_HELP: u32 = 0x008c_7650;

/// Why an ability cannot be unlearned (the classes above).
pub const REFUSE_OWNER: &str = "only the party's abilities can be curated";
pub const REFUSE_NOT_LISTED: &str = "not on the Abilities page";
pub const REFUSE_OVERDRIVE: &str = "Overdrives stay";
pub const REFUSE_STARTING_RAGE: &str = "Kimahri's starting Ronso Rages stay";
pub const REFUSE_STARTING: &str = "abilities a character starts with stay";
pub const REFUSE_NO_START_DATA: &str = "the game's starting abilities could not be read";
pub const REFUSE_LAST_IN_TAB: &str = "the last learned ability in its tab";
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
    if crate::save_borrow::borrowed() {
        return Some(crate::save_borrow::NOT_WHILE_BORROWED);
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

/// What the game keeps per ability: reads, the status list, the command record, the starting abilities, and the
/// game's own functions.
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
    /// The learned-command words character `chr` starts a new game with (kernel `ply_save.bin` `+0x3e`), or `None`
    /// when the game's data cannot be read.
    fn starting_learned(&mut self, chr: u8) -> Option<[u16; 6]>;
    /// Whether a Sphere Grid node kind teaches `cmd` (kernel `panel.bin` `+0x12`), or `None` when the game's data
    /// cannot be read.
    fn grid_teaches(&mut self, cmd: u16) -> Option<bool>;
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

/// Whether `e` is a record of one of the Abilities page's four lists (`MenuAbility_RefreshList`'s test).
#[must_use]
pub fn is_page_entry(e: &StatusEntry) -> bool {
    e.sub == 0 && PAGE_KINDS.contains(&e.kind)
}

/// The page list (tab) the game files `cmd` under, if any.
#[must_use]
pub fn page_list_of(entries: &[StatusEntry], cmd: u16) -> Option<ListRef> {
    entries.iter().find(|e| e.cmd == cmd && is_page_entry(e)).map(|e| ListRef { kind: e.kind, sub: e.sub })
}

/// The page's four lists in the order the game builds the page.
#[must_use]
pub fn page_lists(entries: &[StatusEntry]) -> Vec<ListRef> {
    let mut out: Vec<ListRef> = Vec::new();
    for e in entries {
        let list = ListRef { kind: e.kind, sub: e.sub };
        if is_page_entry(e) && !out.contains(&list) {
            out.push(list);
        }
    }
    out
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

/// The command record's Overdrive cost (`+0x26`): nonzero only for Overdrives.
#[must_use]
pub fn overdrive_cost(b: &mut impl CuratorBackend, cmd: u16) -> u8 {
    let rec = b.command_record(cmd);
    if rec == 0 { 0 } else { b.read_u8(rec.wrapping_add(0x26)) }
}

/// Whether `chr` starts the game with `cmd` learned (its kernel `ply_save.bin` record), `None` when the game's data
/// cannot be read. Shared commands are not in the per-character words.
#[must_use]
pub fn starting(b: &mut impl CuratorBackend, chr: u8, cmd: u16) -> Option<bool> {
    if is_shared(cmd) || cmd < COMMAND_FIRST {
        return Some(false);
    }
    let words = b.starting_learned(chr)?;
    let i = usize::from(cmd & 0xfff);
    Some(words.get(i >> 4).is_some_and(|w| w & (1u16 << (i & 0xf)) != 0))
}

/// How many commands of `list` owner `owner` has learnt.
#[must_use]
pub fn learned_in(b: &mut impl CuratorBackend, entries: &[StatusEntry], owner: u8, list: ListRef) -> usize {
    list_commands(entries, list).into_iter().filter(|&c| learned(b, owner, c)).count()
}

/// Whether a Sphere Grid node kind teaches `cmd` (`panel.bin` record `+0x12`), or `None` without the game's data.
#[must_use]
pub fn grid_taught(b: &mut impl CuratorBackend, cmd: u16) -> Option<bool> {
    b.grid_teaches(cmd)
}

/// Why the learned ability `cmd` of `chr` cannot be unlearned, or `None` when it can. Assumes `cmd` is learned.
#[must_use]
pub fn unlearn_refusal(b: &mut impl CuratorBackend, entries: &[StatusEntry], chr: u8, cmd: u16) -> Option<&'static str> {
    if chr >= PARTY {
        return Some(REFUSE_OWNER);
    }
    if is_starting_ronso_rage(cmd) {
        return Some(REFUSE_STARTING_RAGE);
    }
    let Some(tab) = page_list_of(entries, cmd) else {
        return Some(REFUSE_NOT_LISTED);
    };
    if overdrive_cost(b, cmd) != 0 {
        return Some(REFUSE_OVERDRIVE);
    }
    match starting(b, chr, cmd) {
        None => return Some(REFUSE_NO_START_DATA),
        Some(true) => return Some(REFUSE_STARTING),
        Some(false) => {}
    }
    let others = list_commands(entries, tab).into_iter().filter(|&c| c != cmd && learned(b, chr, c)).count();
    if others == 0 {
        return Some(REFUSE_LAST_IN_TAB);
    }
    None
}

// ---- What the curator unlearned ---------------------------------------------------------------------------------

/// Only an ability the curator unlearned can be learned again.
pub const REFUSE_NOT_KEPT: &str = "only an ability the curator unlearned can be learned again";

/// What the curator unlearned, per party member: cleared again whenever the game gives the bit back. `held` marks
/// commands the rules refused to clear again (for example the tab's last learned one in another save); they are
/// retried when the set changes.
#[derive(Debug, Default, Clone, PartialEq, Eq)]
pub struct Kept {
    lists: [Vec<u16>; PARTY as usize],
    held: [Vec<u16>; PARTY as usize],
}

impl Kept {
    #[must_use]
    pub fn contains(&self, chr: u8, cmd: u16) -> bool {
        self.lists.get(usize::from(chr)).is_some_and(|l| l.contains(&cmd))
    }

    /// Adds `cmd` to `chr`'s list (no-op when already there).
    pub fn add(&mut self, chr: u8, cmd: u16) -> Result<(), String> {
        let Some(list) = self.lists.get_mut(usize::from(chr)) else {
            return Err(REFUSE_OWNER.into());
        };
        if !list.contains(&cmd) {
            if list.len() >= MAX_KEPT {
                return Err(format!("at most {MAX_KEPT} unlearned abilities per character"));
            }
            list.push(cmd);
        }
        self.clear_held();
        Ok(())
    }

    pub fn remove(&mut self, chr: u8, cmd: u16) {
        if let Some(list) = self.lists.get_mut(usize::from(chr)) {
            list.retain(|&c| c != cmd);
        }
        self.clear_held();
    }

    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.lists.iter().all(Vec::is_empty)
    }

    #[must_use]
    pub fn len(&self) -> usize {
        self.lists.iter().map(Vec::len).sum()
    }

    fn held(&self, chr: u8, cmd: u16) -> bool {
        self.held.get(usize::from(chr)).is_some_and(|l| l.contains(&cmd))
    }

    fn hold(&mut self, chr: u8, cmd: u16) {
        if let Some(list) = self.held.get_mut(usize::from(chr))
            && !list.contains(&cmd)
        {
            list.push(cmd);
        }
    }

    fn clear_held(&mut self) {
        for l in &mut self.held {
            l.clear();
        }
    }

    /// Every `(chr, cmd)` kept, in character order.
    pub fn iter(&self) -> impl Iterator<Item = (u8, u16)> + '_ {
        (0u8..).zip(self.lists.iter()).flat_map(|(chr, l)| l.iter().map(move |&c| (chr, c)))
    }

    /// `{"keep":[[cmd,...] x 7]}`.
    #[must_use]
    pub fn to_json(&self) -> Value {
        json!({ "keep": self.lists.iter().map(|l| json!(l)).collect::<Vec<_>>() })
    }

    /// Parses and validates `{"keep":[[cmd,...], ...]}` (at most 7 lists, per-character page commands only:
    /// `0x3000..0x305f`, at most [`MAX_KEPT`] each).
    pub fn from_json(text: &str) -> Result<Self, String> {
        let v: Value = serde_json::from_str(text).map_err(|e| format!("invalid keep JSON: {e}"))?;
        let lists = v.get("keep").and_then(Value::as_array).ok_or_else(|| "missing 'keep' array".to_string())?;
        if lists.len() > usize::from(PARTY) {
            return Err(format!("'keep' has {} lists; at most {PARTY}", lists.len()));
        }
        let mut out = Self::default();
        for (chr, list) in (0u8..).zip(lists) {
            let cmds = list.as_array().ok_or_else(|| format!("keep[{chr}] must be an array"))?;
            if cmds.len() > MAX_KEPT {
                return Err(format!("keep[{chr}] has more than {MAX_KEPT} commands"));
            }
            for c in cmds {
                let id = c
                    .as_u64()
                    .and_then(|n| u16::try_from(n).ok())
                    .filter(|&n| (COMMAND_FIRST..SHARED_FIRST).contains(&n))
                    .ok_or_else(|| format!("keep[{chr}]: {c} is not a character's own command (0x3000..0x305f)"))?;
                out.add(chr, id)?;
            }
        }
        Ok(out)
    }
}

fn kept_cell() -> &'static Mutex<Kept> {
    static CELL: OnceLock<Mutex<Kept>> = OnceLock::new();
    CELL.get_or_init(|| Mutex::new(Kept::default()))
}

/// Whether anything is kept (the frame-boundary check stays one atomic load while nothing is).
static KEPT_ANY: AtomicBool = AtomicBool::new(false);

/// Replaces the kept-unlearned set (the mod pushes its stored list). Returns how many commands are kept.
pub fn set_keep(text: &str) -> Result<usize, String> {
    let kept = Kept::from_json(text)?;
    let n = kept.len();
    let mut cell = kept_cell().lock().unwrap_or_else(PoisonError::into_inner);
    *cell = kept;
    KEPT_ANY.store(n > 0, Ordering::Release);
    Ok(n)
}

/// A copy of the kept-unlearned set.
#[must_use]
pub fn kept_snapshot() -> Kept {
    kept_cell().lock().unwrap_or_else(PoisonError::into_inner).clone()
}

/// `g_BtlAbilityMap` (`MsGetAbilityMap`, 8 x 0x1c bytes): each member's sphere grid totals; `+0x10` holds the six
/// learned-command words the activated nodes teach (what `MsSetSaveParam` ORs back into the save).
pub const ABILITY_MAP: u32 = 0x0113_5e00;
const ABILITY_MAP_SIZE: u32 = 0x1c;

/// Whether `chr`'s activated Sphere Grid nodes teach `cmd` (`g_BtlAbilityMap` `+0x10`): the game will give that bit
/// back by itself.
#[must_use]
pub fn grid_has(b: &mut impl CuratorBackend, chr: u8, cmd: u16) -> bool {
    if chr >= PARTY || is_shared(cmd) || cmd < COMMAND_FIRST {
        return false;
    }
    let i = u32::from(cmd & 0xfff);
    let word = ABILITY_MAP + ABILITY_MAP_SIZE * u32::from(chr) + 0x10 + 2 * (i >> 4);
    i < 6 * 16 && b.read_u16(word) & (1u16 << (i & 0xf)) != 0
}

/// Clears every kept command the game gave back, where the rules still allow it; a refused one is held until the
/// set changes. Returns the `(chr, cmd)` pairs cleared.
pub fn reapply(b: &mut impl CuratorBackend, entries: &[StatusEntry], kept: &mut Kept) -> Vec<(u8, u16)> {
    let mut cleared = Vec::new();
    let items: Vec<(u8, u16)> = kept.iter().collect();
    for (chr, cmd) in items {
        if kept.held(chr, cmd) || !learned(b, chr, cmd) {
            continue;
        }
        if unlearn_refusal(b, entries, chr, cmd).is_some() {
            kept.hold(chr, cmd);
            continue;
        }
        if b.set_save_command(chr, cmd, false).is_ok() && !learned(b, chr, cmd) {
            cleared.push((chr, cmd));
        } else {
            kept.hold(chr, cmd);
        }
    }
    cleared
}

/// Whether any kept command not held is learned right now (the per-update check: reads only).
#[must_use]
pub fn needs_reapply(b: &mut impl CuratorBackend, kept: &Kept) -> bool {
    kept.iter().any(|(chr, cmd)| !kept.held(chr, cmd) && learned(b, chr, cmd))
}

// ---- Read-only sections -----------------------------------------------------------------------------------------

fn list_label(list: ListRef) -> &'static str {
    match list.kind {
        0x40 => "skill",
        0x41 => "special",
        0x44 => "black",
        0x45 => "white",
        _ => "other",
    }
}

fn command_json(b: &mut impl CuratorBackend, entries: &[StatusEntry], kept: &Kept, chr: u8, cmd: u16) -> Value {
    let has = learned(b, chr, cmd);
    let refuse = if has { unlearn_refusal(b, entries, chr, cmd) } else { Some(REFUSE_NOT_LEARNED) };
    let is_kept = kept.contains(chr, cmd);
    json!({
        "cmd": cmd,
        "learned": has,
        "kept": is_kept,
        "held": is_kept && kept.held(chr, cmd),
        "can_unlearn": has && refuse.is_none(),
        "can_learn": is_kept,
        "refuse": refuse,
        "starting": starting(b, chr, cmd),
        "grid_taught": grid_taught(b, cmd),
        "grid_has": grid_has(b, chr, cmd),
    })
}

/// One party member's Abilities-page tabs and what is learned and kept in them.
#[must_use]
pub fn character_json(b: &mut impl CuratorBackend, entries: &[StatusEntry], kept: &Kept, chr: u8) -> Value {
    let mut tabs = Vec::new();
    for list in page_lists(entries) {
        let commands = list_commands(entries, list);
        let learned_count = learned_in(b, entries, chr, list);
        let rows: Vec<Value> = commands.iter().map(|&c| command_json(b, entries, kept, chr, c)).collect();
        tabs.push(json!({
            "kind": list.kind,
            "label": list_label(list),
            "learned": learned_count,
            "total": commands.len(),
            "commands": rows,
        }));
    }
    let unlearned: Vec<Value> = kept
        .iter()
        .filter(|&(c, _)| c == chr)
        .map(|(_, cmd)| command_json(b, entries, kept, chr, cmd))
        .collect();
    json!({ "chr": chr, "tabs": tabs, "unlearned": unlearned })
}

/// What Triangle › Abilities shows and has under its cursor, with the rules' answer for that row.
#[must_use]
pub fn selection_json(
    b: &mut impl CuratorBackend,
    entries: &[StatusEntry],
    kept: &Kept,
    page: &crate::abilities::AbilitiesState,
) -> Value {
    let open = page.flags & crate::abilities::FLAG_OPEN != 0;
    let cursor = if open && page.rows > 0 && page.cursor_row >= 0 {
        let k = usize::from(page.column) + 2 * usize::try_from(page.cursor_row).unwrap_or(0);
        Some(k.min(usize::from(page.rows) - 1).min(page.row.len() - 1))
    } else {
        None
    };
    let cmd = cursor.map(|k| page.row[k].id);
    let (has, refuse) = match cmd {
        Some(c) if page.chr < PARTY => {
            let has = learned(b, page.chr, c);
            (has, if has { unlearn_refusal(b, entries, page.chr, c) } else { Some(REFUSE_NOT_LEARNED) })
        }
        Some(_) => (false, Some(REFUSE_OWNER)),
        None => (false, None),
    };
    json!({
        "page_open": open,
        "list_ready": page.flags & crate::abilities::FLAG_LIST_READY != 0,
        "chr": if open { page.chr } else { 0xff },
        "rows": page.rows,
        "cursor": cursor,
        "cmd": cmd,
        "learned": has,
        "can_unlearn": has && refuse.is_none(),
        "refuse": refuse,
        "kept": cmd.is_some_and(|c| kept.contains(page.chr, c)),
        "grid_has": cmd.is_some_and(|c| grid_has(b, page.chr, c)),
    })
}

/// Reads a named section: `"selection"` (the Abilities page's cursor), `"character:N"` (`N` in `0..7`), `"keep"`, or
/// `"command:CHR:CMD"` (decimal; the rules' answer for one ability of one party member).
pub fn read_section(
    b: &mut impl CuratorBackend,
    page: &crate::abilities::AbilitiesState,
    kept: &Kept,
    section: &str,
) -> Result<Value, String> {
    if section == "keep" {
        return Ok(kept.to_json());
    }
    let entries = status_entries(b);
    if section == "selection" {
        return Ok(selection_json(b, &entries, kept, page));
    }
    if let Some(n) = section.strip_prefix("character:") {
        let chr: u8 = n.parse().map_err(|_| format!("unknown ability section '{section}'"))?;
        if chr >= PARTY {
            return Err(format!("character index {chr} out of range (0..{})", PARTY - 1));
        }
        return Ok(character_json(b, &entries, kept, chr));
    }
    if let Some(rest) = section.strip_prefix("command:") {
        // "command:CHR:CMD": the rules' answer for one row (the page's hover and cursor ask it)
        let bad = || format!("unknown ability section '{section}'");
        let (c, id) = rest.split_once(':').ok_or_else(bad)?;
        let chr: u8 = c.parse().map_err(|_| bad())?;
        let cmd: u16 = id.parse().map_err(|_| bad())?;
        if chr >= PARTY {
            return Err(format!("character index {chr} out of range (0..{})", PARTY - 1));
        }
        if !(COMMAND_FIRST..=COMMAND_LAST).contains(&cmd) {
            return Err(format!("command id {cmd} out of range (0x3000..0x3fff)"));
        }
        let mut v = command_json(b, &entries, kept, chr, cmd);
        v["chr"] = json!(chr);
        return Ok(v);
    }
    Err(format!("unknown ability section '{section}'"))
}

// ---- Typed edit -------------------------------------------------------------------------------------------------

/// A single validated ability edit.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum CuratorEdit {
    /// Learn again (`true`) or unlearn (`false`) command `cmd` for party member `chr` (`0..7`).
    SetAbility { chr: u8, cmd: u16, learned: bool },
}

/// Parses and validates a JSON edit request before queuing it.
pub fn parse_edit(request_json: &str) -> Result<CuratorEdit, String> {
    let v: Value = serde_json::from_str(request_json).map_err(|e| format!("invalid ability edit JSON: {e}"))?;
    let op = v.get("op").and_then(Value::as_str).ok_or_else(|| "missing 'op' field".to_string())?;
    if op != "set_ability" {
        return Err(format!("unknown ability edit op '{op}'"));
    }
    let n = v.get("chr").and_then(Value::as_u64).ok_or_else(|| "set_ability: 'chr' must be 0..6".to_string())?;
    let Ok(chr) = u8::try_from(n) else {
        return Err(format!("set_ability: character index {n} out of range (0..{})", PARTY - 1));
    };
    if chr >= PARTY {
        return Err(format!("set_ability: character index {n} out of range (0..{})", PARTY - 1));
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
    Ok(CuratorEdit::SetAbility { chr, cmd, learned })
}

/// Brings the open Abilities page's list window back in line with a rebuilt list, as the game's own member switch
/// does: lines and row count, a cursor that still points at a row, the top line, then the help text.
fn settle_page(b: &mut impl CuratorBackend, rows: u32) -> Result<(), String> {
    let w = b.read_u32(ITEM_WINDOW);
    if w == 0 {
        return Err("the Abilities list window is missing".into());
    }
    #[allow(clippy::cast_possible_truncation)] // at most 0x200 rows
    b.write_u16(w.wrapping_add(0x30), rows.div_ceil(2) as u16);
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

/// Rebuilds the open Abilities page's list for `chr` (the game's own `MenuAbility_RefreshList`) and keeps its cursor
/// on a row. Returns the row counts before and after.
fn refresh_page(b: &mut impl CuratorBackend, chr: u8) -> Result<(u32, u32), String> {
    let before = b.read_u32(MENU_ITEM_ROWS);
    b.refresh_list(chr)?;
    let after = b.read_u32(MENU_ITEM_ROWS);
    settle_page(b, after)?;
    Ok((before, after))
}

/// Applies one validated [`CuratorEdit`]. `page_chr` is the character Triangle › Abilities shows, when it is open:
/// its list is rebuilt and its cursor kept on a row. Unlearning adds the command to `kept`; learning again takes it
/// out and sets the bit back only when the character's activated grid nodes teach it (otherwise the game gives it
/// back when the node is activated).
pub fn apply_edit(
    b: &mut impl CuratorBackend,
    edit: &CuratorEdit,
    page_chr: Option<u8>,
    kept: &mut Kept,
) -> Result<Value, String> {
    let CuratorEdit::SetAbility { chr, cmd, learned: want } = *edit;
    if chr >= PARTY {
        return Err(REFUSE_OWNER.into());
    }
    if !want && is_starting_ronso_rage(cmd) {
        return Err(REFUSE_STARTING_RAGE.into());
    }
    let entries = status_entries(b);
    let Some(tab) = page_list_of(&entries, cmd) else {
        return Err(REFUSE_NOT_LISTED.into());
    };
    let before = learned(b, chr, cmd);
    let tab_before = learned_in(b, &entries, chr, tab);
    if want {
        if !kept.contains(chr, cmd) {
            return Err(REFUSE_NOT_KEPT.into());
        }
        kept.remove(chr, cmd);
        if !before && grid_has(b, chr, cmd) {
            b.set_save_command(chr, cmd, true)?;
        }
    } else {
        if !before {
            return Err(REFUSE_NOT_LEARNED.into());
        }
        if let Some(why) = unlearn_refusal(b, &entries, chr, cmd) {
            return Err(why.into());
        }
        b.set_save_command(chr, cmd, false)?;
        if learned(b, chr, cmd) {
            return Err("the game did not keep the change".into());
        }
        kept.add(chr, cmd)?;
    }
    let after = learned(b, chr, cmd);
    let (rows_before, rows_after, page_refreshed) = if page_chr == Some(chr) && before != after {
        let (r0, r1) = refresh_page(b, chr)?;
        (r0, r1, true)
    } else {
        (0, 0, false)
    };
    Ok(json!({
        "ok": true,
        "op": "set_ability",
        "chr": chr,
        "cmd": cmd,
        "learned_before": before,
        "learned_after": after,
        "changed": before != after,
        "grid_taught": grid_taught(b, cmd),
        "grid_has": grid_has(b, chr, cmd),
        "tab": json!({ "kind": tab.kind, "label": list_label(tab) }),
        "tab_learned_before": tab_before,
        "tab_learned_after": learned_in(b, &entries, chr, tab),
        "page_refreshed": page_refreshed,
        "rows_before": rows_before,
        "rows_after": rows_after,
        "keep": kept.to_json()["keep"].clone(),
    }))
}

// ---- Backends ---------------------------------------------------------------------------------------------------

fn start_cache() -> &'static Mutex<[Option<[u16; 6]>; PARTY as usize]> {
    static CACHE: OnceLock<Mutex<[Option<[u16; 6]>; PARTY as usize]>> = OnceLock::new();
    CACHE.get_or_init(|| Mutex::new([None; PARTY as usize]))
}

/// The starting learned words of `chr` from the game's `ply_save.bin`, read once.
fn cached_start(chr: u8) -> Option<[u16; 6]> {
    let idx = usize::from(chr);
    if idx >= usize::from(PARTY) {
        return None;
    }
    if let Some(v) = start_cache().lock().unwrap_or_else(PoisonError::into_inner)[idx] {
        return Some(v);
    }
    let loaded = crate::classic::classic().ply_save_learned(chr)?;
    start_cache().lock().unwrap_or_else(PoisonError::into_inner)[idx] = Some(loaded);
    Some(loaded)
}

/// The commands the Sphere Grid teaches, from the game's `panel.bin`, read once.
fn cached_grid_teaches(cmd: u16) -> Option<bool> {
    static TAUGHT: OnceLock<Mutex<Option<Vec<u16>>>> = OnceLock::new();
    let cell = TAUGHT.get_or_init(|| Mutex::new(None));
    let mut taught = cell.lock().unwrap_or_else(PoisonError::into_inner);
    if taught.is_none() {
        *taught = crate::classic::classic().grid_taught_commands();
    }
    taught.as_ref().map(|t| t.binary_search(&cmd).is_ok())
}

/// The live backend: guest memory and the game's own functions on the game thread.
struct ExecCurator<'a>(&'a mut ffx_host::exec::Exec);

impl CuratorBackend for ExecCurator<'_> {
    fn read_u8(&mut self, addr: u32) -> u8 {
        ffx_bridge::Mem::read(&self.0.mem(), addr)
    }
    fn read_u16(&mut self, addr: u32) -> u16 {
        ffx_bridge::Mem::read(&self.0.mem(), addr)
    }
    fn read_u32(&mut self, addr: u32) -> u32 {
        ffx_bridge::Mem::read(&self.0.mem(), addr)
    }
    fn write_u16(&mut self, addr: u32, v: u16) {
        ffx_bridge::Mem::write(&mut self.0.mem(), addr, v);
    }
    fn write_u32(&mut self, addr: u32, v: u32) {
        ffx_bridge::Mem::write(&mut self.0.mem(), addr, v);
    }
    fn status_records(&mut self) -> u32 {
        let mut mem = self.0.mem();
        ffx_battle::menu::bridge::ms_menu_status_num(&mut mem, 0, 0)
    }
    fn command_record(&mut self, cmd: u16) -> u32 {
        let mem = self.0.mem();
        let table: u32 = ffx_bridge::Mem::read(&mem, crate::abilities::COMMAND_TABLE);
        if table == 0 {
            return 0;
        }
        ffx_kernel::bridge::excel_data(&mem, i32::from(cmd & 0xfff), table).0
    }
    fn starting_learned(&mut self, chr: u8) -> Option<[u16; 6]> {
        cached_start(chr)
    }
    fn grid_teaches(&mut self, cmd: u16) -> Option<bool> {
        cached_grid_teaches(cmd)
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
        ffx_bridge::Mem::read(&self.0, addr)
    }
    fn read_u16(&mut self, addr: u32) -> u16 {
        ffx_bridge::Mem::read(&self.0, addr)
    }
    fn read_u32(&mut self, addr: u32) -> u32 {
        ffx_bridge::Mem::read(&self.0, addr)
    }
    fn write_u16(&mut self, _addr: u32, _v: u16) {}
    fn write_u32(&mut self, _addr: u32, _v: u32) {}
    fn status_records(&mut self) -> u32 {
        ffx_battle::menu::bridge::ms_menu_status_num(&mut self.0, 0, 0)
    }
    fn command_record(&mut self, cmd: u16) -> u32 {
        let table: u32 = ffx_bridge::Mem::read(&self.0, crate::abilities::COMMAND_TABLE);
        if table == 0 {
            return 0;
        }
        ffx_kernel::bridge::excel_data(&self.0, i32::from(cmd & 0xfff), table).0
    }
    fn starting_learned(&mut self, chr: u8) -> Option<[u16; 6]> {
        cached_start(chr)
    }
    fn grid_teaches(&mut self, cmd: u16) -> Option<bool> {
        cached_grid_teaches(cmd)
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

fn open_page_chr(arena: &std::sync::Arc<ffx_host::arena::Arena>) -> Option<u8> {
    let page = page_state(arena);
    (page.flags & crate::abilities::FLAG_OPEN != 0 && page.chr < PARTY).then_some(page.chr)
}

/// Runs one queued [`CuratorEdit`] on the game thread at a frame boundary: re-checks [`gate`], applies the edit,
/// logs one line, and returns the JSON result string.
pub(crate) fn run(exec: &mut ffx_host::exec::Exec, edit: &CuratorEdit) -> String {
    if let Some(why) = gate(exec.arena()) {
        return json!({ "ok": false, "error": why }).to_string();
    }
    let page_chr = open_page_chr(exec.arena());
    let mut kept = kept_cell().lock().unwrap_or_else(PoisonError::into_inner);
    let mut backend = ExecCurator(exec);
    let out = match apply_edit(&mut backend, edit, page_chr, &mut kept) {
        Ok(v) => {
            eprintln!("ffx ability_curator: applied {edit:?}: {v}");
            v.to_string()
        }
        Err(e) => {
            eprintln!("ffx ability_curator: refused {edit:?}: {e}");
            json!({ "ok": false, "error": e }).to_string()
        }
    };
    KEPT_ANY.store(!kept.is_empty(), Ordering::Release);
    out
}

/// Per frame boundary on the game thread (`run_frame_jobs`): when the game gave back a kept command and the
/// [`gate`] allows an edit (never in battle), clears it again and rebuilds the open Abilities page.
pub(crate) fn observe(exec: &mut ffx_host::exec::Exec) {
    if !KEPT_ANY.load(Ordering::Acquire) {
        return;
    }
    let mut kept = kept_cell().lock().unwrap_or_else(PoisonError::into_inner);
    if gate(exec.arena()).is_some() {
        return;
    }
    let page_chr = open_page_chr(exec.arena());
    let mut backend = ExecCurator(exec);
    if !needs_reapply(&mut backend, &kept) {
        return;
    }
    let entries = status_entries(&mut backend);
    let cleared = reapply(&mut backend, &entries, &mut kept);
    if cleared.is_empty() {
        return;
    }
    eprintln!("ffx ability_curator: cleared again after the game gave them back: {cleared:x?}");
    if let Some(chr) = page_chr
        && cleared.iter().any(|&(c, _)| c == chr)
        && let Err(e) = refresh_page(&mut backend, chr)
    {
        eprintln!("ffx ability_curator: page refresh failed: {e}");
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::abilities::{ABILITY_BIT, AbilitiesState, FLAG_LIST_READY, FLAG_OPEN, Row};
    use ffx_bridge::{Mem, VecMem};
    use std::collections::HashMap;

    /// Guest memory from the save block to past `g_BtlDamageRates` (`0x02311240`): every fixture address below.
    const MEM_BASE: u32 = 0x0110_0000;
    const MEM_LEN: usize = 0x0130_0000;
    /// `MsMenuStatusNum`'s table pointer (`st_number.bin`).
    const STATUS_ROM: u32 = 0x0112_a958;
    const STATUS_BASE: u32 = 0x0180_0000;
    /// The status table's header (count, one 12-byte segment) ends before its records.
    const STATUS_DATA: u32 = 0x20;
    const TABLE: u32 = 0x0182_0000;
    const CMD_BASE: u32 = TABLE + 0x100;
    const LIST_W: u32 = 0x0183_0000;
    const REC: u32 = 0x00c5_a320;
    const MENU_ITEM_LIST: u32 = 0x0159_7770;

    /// The shape of the shipped `st_number.bin`, cut down: the page's four lists, Tidus's Overdrive techniques,
    /// Kimahri's Ronso Rages, a fixed command, and an aeon's list.
    const LISTS: &[(u8, u8, &[u16])] = &[
        (0x40, 0, &[0x3006, 0x3007, 0x305a]),
        (0x41, 0, &[0x3016, 0x3017]),
        (0x44, 0, &[0x3041, 0x3042, 0x3043]),
        (0x45, 0, &[0x302b, 0x302c]),
        (0x00, 0, &[0x3060, 0x3061]),
        (0x03, 0, &[0x3068, 0x3069, 0x306a]),
        (0x00, 0x48, &[0x3000]),
        (0x08, 1, &[0x30cc]),
    ];
    /// Yuna (1) starts with the first white spell.
    const YUNA_START: u16 = 0x302b;

    struct MemCurator {
        mem: VecMem,
        start: Option<[[u16; 6]; PARTY as usize]>,
        list_calls: u32,
        help_calls: u32,
    }

    impl MemCurator {
        fn new() -> Self {
            let mut mem = VecMem::new(MEM_BASE, MEM_LEN);
            // st_number.bin as the game reads it: the table pointer, one segment, record 0 = the 4-byte records
            mem.write(STATUS_ROM, STATUS_BASE);
            mem.write(STATUS_BASE, 1u16);
            mem.write(STATUS_BASE + 8, 0u16);
            mem.write(STATUS_BASE + 10, 0u16);
            mem.write(STATUS_BASE + 12, 4u16);
            mem.write(STATUS_BASE + 14, 0u16);
            mem.write(STATUS_BASE + 16, STATUS_DATA);
            let mut at = STATUS_BASE + STATUS_DATA;
            for (kind, sub, cmds) in LISTS {
                for &cmd in *cmds {
                    mem.write(at, *kind);
                    mem.write(at + 1, *sub);
                    mem.write(at + 2, cmd);
                    at += 4;
                }
            }
            mem.write(at, STATUS_END);
            // one kernel segment of command records: ids 0..=0xff, 0x60 bytes each, usable in the field
            mem.write(crate::abilities::COMMAND_TABLE, TABLE);
            mem.write(TABLE, 1u16);
            mem.write(TABLE + 8, 0u16);
            mem.write(TABLE + 10, 0xffu16);
            mem.write(TABLE + 12, 0x60u16);
            mem.write(TABLE + 14, 0u16);
            mem.write(TABLE + 16, 0x100u32);
            for id in 0..=0xffu32 {
                mem.write(CMD_BASE + id * 0x60 + 0x22, 0x40u8);
            }
            for chr in 0..u32::from(PARTY) {
                let p = PLY_SAVE + chr * PLY_SAVE_SIZE;
                mem.write(p + 0x20, 99u32);
                // no weapon or armour (MsGetSaveWeapon(0xff) is none)
                mem.write(p + 0x2d, 0xffu8);
                mem.write(p + 0x2e, 0xffu8);
            }
            mem.write(ITEM_WINDOW, LIST_W);
            mem.write(LIST_W + 0x3a, 9u16);
            let mut start = [[0u16; 6]; PARTY as usize];
            let i = usize::from(YUNA_START & 0xfff);
            start[1][i >> 4] |= 1 << (i & 0xf);
            Self { mem, start: Some(start), list_calls: 0, help_calls: 0 }
        }

        fn learn(&mut self, chr: u8, cmd: u16) {
            ffx_battle::ability::bridge::ms_set_save_command(&mut self.mem, u32::from(chr), u32::from(cmd), 1);
        }

        fn forget(&mut self, chr: u8, cmd: u16) {
            ffx_battle::ability::bridge::ms_set_save_command(&mut self.mem, u32::from(chr), u32::from(cmd), 0);
        }

        /// Marks `cmd` as taught by an activated Sphere Grid node of `chr` (`g_BtlAbilityMap` `+0x10`).
        fn grid_teach(&mut self, chr: u8, cmd: u16) {
            let i = u32::from(cmd & 0xfff);
            let at = ABILITY_MAP + ABILITY_MAP_SIZE * u32::from(chr) + 0x10 + 2 * (i >> 4);
            let w: u16 = self.mem.read(at);
            self.mem.write(at, w | (1 << (i & 0xf)));
        }

        fn overdrive_cost(&mut self, cmd: u16, cost: u8) {
            self.mem.write(CMD_BASE + u32::from(cmd & 0xfff) * 0x60 + 0x26, cost);
        }

        /// `MsSetSaveParam(chr)`: what the game runs after a load, leaving the sphere grid, equipping...
        fn game_regrant(&mut self, chr: u8) {
            ffx_battle::save_param::bridge::ms_set_save_param(&mut self.mem, u32::from(chr));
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
            for a in (PLY_SAVE..PLY_SAVE + 18 * PLY_SAVE_SIZE).chain(SAVE_DATA_BASE..SAVE_DATA_BASE + 0x4000) {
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
            let table: u32 = self.mem.read(crate::abilities::COMMAND_TABLE);
            ffx_kernel::bridge::excel_data(&self.mem, i32::from(cmd & 0xfff), table).0
        }
        fn starting_learned(&mut self, chr: u8) -> Option<[u16; 6]> {
            self.start.and_then(|s| s.get(usize::from(chr)).copied())
        }
        fn grid_teaches(&mut self, cmd: u16) -> Option<bool> {
            // the grid teaches every page command here but the first skill (as panel.bin teaches no starting-only one)
            Some(cmd != 0x3006 && cmd < SHARED_FIRST)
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

    fn unlearn(b: &mut MemCurator, kept: &mut Kept, chr: u8, cmd: u16) -> Result<Value, String> {
        apply_edit(b, &CuratorEdit::SetAbility { chr, cmd, learned: false }, None, kept)
    }

    fn learn_again(b: &mut MemCurator, kept: &mut Kept, chr: u8, cmd: u16) -> Result<Value, String> {
        apply_edit(b, &CuratorEdit::SetAbility { chr, cmd, learned: true }, None, kept)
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
    fn unlearn_refuses_anything_off_the_abilities_page() {
        let mut b = MemCurator::new();
        let entries = b.entries();
        for cmd in [0x3006, 0x3007] {
            b.learn(0, cmd);
        }
        // the basic battle commands, a fixed command, Overdrive techniques and aeon commands: in no page list
        for cmd in [0x3000, 0x3001, 0x3005, 0x3060, 0x3061, 0x30cc, 0x3123] {
            b.learn(0, cmd);
            assert_eq!(unlearn_refusal(&mut b, &entries, 0, cmd), Some(REFUSE_NOT_LISTED), "{cmd:#x}");
            let mut kept = Kept::default();
            assert_eq!(unlearn(&mut b, &mut kept, 0, cmd).unwrap_err(), REFUSE_NOT_LISTED);
            assert!(learned(&mut b, 0, cmd) && kept.is_empty(), "the bit stays, nothing kept");
        }
        // the page's lists are per-character bits: another member's skill is not Tidus's
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x3006), None);
        // only party members: the guest slot and every aeon are refused
        b.learn(7, 0x3006);
        b.learn(8, 0x3006);
        for chr in [7, 8, 0x11, 0x12, 200] {
            assert_eq!(unlearn_refusal(&mut b, &entries, chr, 0x3006), Some(REFUSE_OWNER), "owner {chr}");
            let mut kept = Kept::default();
            assert_eq!(unlearn(&mut b, &mut kept, chr, 0x3006).unwrap_err(), REFUSE_OWNER);
        }
    }

    #[test]
    fn unlearn_refuses_an_overdrive() {
        let mut b = MemCurator::new();
        let entries = b.entries();
        for cmd in [0x3016, 0x3017] {
            b.learn(2, cmd);
        }
        assert_eq!(unlearn_refusal(&mut b, &entries, 2, 0x3016), None);
        b.overdrive_cost(0x3016, 1);
        assert_eq!(unlearn_refusal(&mut b, &entries, 2, 0x3016), Some(REFUSE_OVERDRIVE));
        let mut kept = Kept::default();
        assert_eq!(unlearn(&mut b, &mut kept, 2, 0x3016).unwrap_err(), REFUSE_OVERDRIVE);
        assert!(learned(&mut b, 2, 0x3016));
    }

    #[test]
    fn unlearn_refuses_kimahris_starting_rages() {
        let mut b = MemCurator::new();
        let entries = b.entries();
        for cmd in [0x3068, 0x3069, 0x306a] {
            b.learn(3, cmd);
        }
        for cmd in [0x3068, 0x3069] {
            assert_eq!(unlearn_refusal(&mut b, &entries, 3, cmd), Some(REFUSE_STARTING_RAGE));
            let mut kept = Kept::default();
            assert_eq!(unlearn(&mut b, &mut kept, 3, cmd).unwrap_err(), REFUSE_STARTING_RAGE);
            assert!(learned(&mut b, 3, cmd));
        }
        // a Rage learned by Lancet is no page ability either: the Rages are Kimahri's Overdrive list
        assert_eq!(unlearn_refusal(&mut b, &entries, 3, 0x306a), Some(REFUSE_NOT_LISTED));
    }

    #[test]
    fn unlearn_refuses_a_starting_ability() {
        let mut b = MemCurator::new();
        let entries = b.entries();
        b.learn(1, YUNA_START);
        b.learn(1, 0x302c);
        assert_eq!(starting(&mut b, 1, YUNA_START), Some(true));
        assert_eq!(starting(&mut b, 1, 0x302c), Some(false));
        assert_eq!(starting(&mut b, 0, YUNA_START), Some(false), "per character");
        assert_eq!(unlearn_refusal(&mut b, &entries, 1, YUNA_START), Some(REFUSE_STARTING));
        assert_eq!(unlearn_refusal(&mut b, &entries, 1, 0x302c), None);
        let mut kept = Kept::default();
        assert_eq!(unlearn(&mut b, &mut kept, 1, YUNA_START).unwrap_err(), REFUSE_STARTING);
        assert!(learned(&mut b, 1, YUNA_START));
        // another member who learnt the same spell later can drop it (with another white spell kept)
        b.learn(0, YUNA_START);
        b.learn(0, 0x302c);
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, YUNA_START), None);
        // without the game's data nothing is unlearned
        b.start = None;
        assert_eq!(unlearn_refusal(&mut b, &entries, 1, 0x302c), Some(REFUSE_NO_START_DATA));
    }

    #[test]
    fn unlearn_refuses_the_last_learned_ability_in_a_tab() {
        let mut b = MemCurator::new();
        let entries = b.entries();
        let mut kept = Kept::default();
        b.learn(0, 0x3006);
        b.learn(0, 0x3007);
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x3006), None);
        unlearn(&mut b, &mut kept, 0, 0x3006).unwrap();
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x3007), Some(REFUSE_LAST_IN_TAB));
        assert_eq!(unlearn(&mut b, &mut kept, 0, 0x3007).unwrap_err(), REFUSE_LAST_IN_TAB);
        assert!(learned(&mut b, 0, 0x3007));
        // abilities in other tabs do not count; another member's skills neither
        b.learn(0, 0x3041);
        b.learn(1, 0x3006);
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x3007), Some(REFUSE_LAST_IN_TAB));
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x3041), Some(REFUSE_LAST_IN_TAB));
        // not learned at all
        assert_eq!(unlearn(&mut b, &mut kept, 0, 0x305a).unwrap_err(), REFUSE_NOT_LEARNED);
    }

    // ---- the edit, the kept set and the game's re-grant ---------------------------------------------------------

    #[test]
    fn unlearn_writes_only_the_one_bit_and_keeps_it() {
        let mut b = MemCurator::new();
        for cmd in [0x3006, 0x3007, 0x305a] {
            b.learn(2, cmd);
        }
        b.learn(0, 0x3006);
        let before = b.snapshot();
        let mut kept = Kept::default();
        let ok = unlearn(&mut b, &mut kept, 2, 0x3006).unwrap();
        assert_eq!(ok["ok"], true);
        assert_eq!(ok["learned_before"], true);
        assert_eq!(ok["learned_after"], false);
        assert_eq!(ok["changed"], true);
        assert_eq!(ok["tab"], json!({ "kind": 0x40, "label": "skill" }));
        assert_eq!(ok["tab_learned_before"], 3);
        assert_eq!(ok["tab_learned_after"], 2);
        assert_eq!(ok["keep"][2], json!([0x3006]));
        let after = b.snapshot();
        let changed: Vec<usize> = (0..before.len()).filter(|&i| before[i] != after[i]).collect();
        assert_eq!(changed.len(), 1, "one byte of the save differs: {changed:?}");
        let (addr, _) = command_bit(2, 0x3006).unwrap();
        assert_eq!((PLY_SAVE + changed[0] as u32) & !1, addr & !1);
        assert!(learned(&mut b, 0, 0x3006), "another character's bit is untouched");
        assert!(kept.contains(2, 0x3006) && !kept.contains(0, 0x3006));
    }

    #[test]
    fn the_game_regrants_a_grid_taught_bit_and_the_curator_clears_it_again() {
        let mut b = MemCurator::new();
        let entries = b.entries();
        for cmd in [0x3006, 0x3007] {
            b.learn(4, cmd);
            b.grid_teach(4, cmd);
        }
        let mut kept = Kept::default();
        unlearn(&mut b, &mut kept, 4, 0x3006).unwrap();
        assert!(!learned(&mut b, 4, 0x3006));
        assert!(grid_has(&mut b, 4, 0x3006), "the node stays activated");
        // the game's MsSetSaveParam (after a load, the sphere grid, equipping) ORs the grid's bits back
        b.game_regrant(4);
        assert!(learned(&mut b, 4, 0x3006), "the game re-grants the bit");
        assert!(needs_reapply(&mut b, &kept));
        assert_eq!(reapply(&mut b, &entries, &mut kept), vec![(4, 0x3006)]);
        assert!(!learned(&mut b, 4, 0x3006) && learned(&mut b, 4, 0x3007));
        assert!(!needs_reapply(&mut b, &kept));
        // learning again sets the bit back (the node is activated) and stops the curator clearing it
        let back = learn_again(&mut b, &mut kept, 4, 0x3006).unwrap();
        assert_eq!(back["learned_after"], true);
        assert!(kept.is_empty());
        b.game_regrant(4);
        assert!(reapply(&mut b, &entries, &mut kept).is_empty());
        assert!(learned(&mut b, 4, 0x3006));
    }

    #[test]
    fn reapply_holds_what_the_rules_now_refuse() {
        let mut b = MemCurator::new();
        let entries = b.entries();
        b.learn(5, 0x3041);
        b.learn(5, 0x3042);
        let mut kept = Kept::default();
        unlearn(&mut b, &mut kept, 5, 0x3041).unwrap();
        // another save: only the kept spell is learned in that tab; clearing it would empty the tab
        b.forget(5, 0x3042);
        b.learn(5, 0x3041);
        assert!(reapply(&mut b, &entries, &mut kept).is_empty());
        assert!(learned(&mut b, 5, 0x3041), "the tab keeps its last spell");
        assert!(!needs_reapply(&mut b, &kept), "held, so the boundary check stays quiet");
        // a change to the set lets it be tried again
        kept.add(5, 0x3043).unwrap();
        b.learn(5, 0x3042);
        assert_eq!(reapply(&mut b, &entries, &mut kept), vec![(5, 0x3041)]);
    }

    #[test]
    fn learn_again_needs_a_kept_ability_and_only_restores_grid_bits() {
        let mut b = MemCurator::new();
        let mut kept = Kept::default();
        b.learn(0, 0x3006);
        b.learn(0, 0x3007);
        assert_eq!(learn_again(&mut b, &mut kept, 0, 0x305a).unwrap_err(), REFUSE_NOT_KEPT, "no free abilities");
        assert!(!learned(&mut b, 0, 0x305a));
        // not taught by the grid (learnt elsewhere): learn again takes it off the list; the bit comes back when
        // the game teaches it again
        unlearn(&mut b, &mut kept, 0, 0x3006).unwrap();
        let back = learn_again(&mut b, &mut kept, 0, 0x3006).unwrap();
        assert_eq!(back["learned_after"], false);
        assert_eq!(back["grid_has"], false);
        assert!(kept.is_empty());
        // taught by the grid: the bit is set back at once
        b.learn(0, 0x3006);
        b.grid_teach(0, 0x3006);
        unlearn(&mut b, &mut kept, 0, 0x3006).unwrap();
        assert_eq!(learn_again(&mut b, &mut kept, 0, 0x3006).unwrap()["learned_after"], true);
        assert!(learned(&mut b, 0, 0x3006));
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
        let mut kept = Kept::default();
        let edit = CuratorEdit::SetAbility { chr: 0, cmd: 0x3042, learned: false };
        let ok = apply_edit(&mut b, &edit, Some(0), &mut kept).unwrap();
        assert_eq!(ok["page_refreshed"], true);
        assert_eq!(ok["rows_before"], 7);
        assert_eq!(ok["rows_after"], 6);
        assert_eq!(b.list_calls, calls + 1, "the game's own MenuAbility_RefreshList rebuilt the list");
        assert_eq!(b.page_list(), vec![0x3006, 0x3007, 0x305a, 0x3016, 0x3017, 0x3041]);
        assert_eq!(b.mem.read::<u16>(LIST_W + 0x30), 3, "(rows + 1) / 2 lines");
        assert_eq!(b.mem.read::<u16>(LIST_W + 0x94), 6);
        assert_eq!(b.mem.read::<u16>(LIST_W + 0x48), 2, "the last item: row 2 ...");
        assert_eq!(b.mem.read::<u32>(LIST_W + 0x58), 1, "... right column");
        assert_eq!(b.mem.read::<u16>(LIST_W + 0x32), 2, "the top line follows the cursor up");
        assert_eq!(b.help_calls, 1, "the help text is refreshed once");
        // another member's page is not touched
        b.learn(1, 0x3006);
        b.learn(1, 0x3007);
        let other = CuratorEdit::SetAbility { chr: 1, cmd: 0x3006, learned: false };
        assert_eq!(apply_edit(&mut b, &other, Some(0), &mut kept).unwrap()["page_refreshed"], false);
    }

    #[test]
    fn parse_edit_and_keep_validate_inputs() {
        assert_eq!(
            parse_edit(r#"{"op":"set_ability","chr":3,"cmd":12294,"learned":false}"#),
            Ok(CuratorEdit::SetAbility { chr: 3, cmd: 0x3006, learned: false })
        );
        for bad in [
            "not json",
            r#"{"chr":0,"cmd":12294,"learned":false}"#,
            r#"{"op":"set_ronso_rage","chr":0,"cmd":12294,"learned":false}"#,
            r#"{"op":"set_ability","chr":7,"cmd":12294,"learned":false}"#,
            r#"{"op":"set_ability","chr":-1,"cmd":12294,"learned":false}"#,
            r#"{"op":"set_ability","chr":0,"cmd":12287,"learned":false}"#,
            r#"{"op":"set_ability","chr":0,"cmd":16384,"learned":false}"#,
            r#"{"op":"set_ability","chr":0,"cmd":12294}"#,
            r#"{"op":"set_ability","chr":0,"cmd":12294,"learned":"no"}"#,
        ] {
            assert!(parse_edit(bad).is_err(), "{bad}");
        }
        let k = Kept::from_json(r#"{"keep":[[12294],[],[12295,12294]]}"#).unwrap();
        assert!(k.contains(0, 0x3006) && k.contains(2, 0x3007) && k.contains(2, 0x3006));
        assert_eq!(k.len(), 3);
        assert_eq!(Kept::from_json(&k.to_json().to_string()).unwrap(), k);
        for bad in [
            "[]",
            r#"{"keep":[[],[],[],[],[],[],[],[]]}"#,
            r#"{"keep":[[12384]]}"#,
            r#"{"keep":[[100]]}"#,
            r#"{"keep":[["a"]]}"#,
            r#"{"keep":[12294]}"#,
        ] {
            assert!(Kept::from_json(bad).is_err(), "{bad}");
        }
        let many: Vec<u16> = (0x3000..0x3000 + MAX_KEPT as u16).map(|c| c.min(0x305f)).collect();
        let folded = Kept::from_json(&json!({ "keep": [many.clone()] }).to_string()).expect("duplicates fold");
        assert_eq!(folded.len(), 0x60);
        let mut too_many = many;
        too_many.push(0x3000);
        assert!(Kept::from_json(&json!({ "keep": [too_many] }).to_string()).is_err(), "length is capped");
    }

    // ---- the read-only sections ---------------------------------------------------------------------------------

    fn page_with(chr: u8, rows: &[u16], cursor: (i16, u8)) -> AbilitiesState {
        let mut s = AbilitiesState {
            flags: FLAG_OPEN | FLAG_LIST_READY,
            chr,
            rows: rows.len() as u16,
            cursor_row: cursor.0,
            column: cursor.1,
            ..AbilitiesState::default()
        };
        for (i, id) in rows.iter().enumerate() {
            s.row[i] = Row { id: *id, ..Row::default() };
        }
        s
    }

    #[test]
    fn sections_describe_the_selection_and_the_characters_tabs() {
        let mut b = MemCurator::new();
        for cmd in [0x3006, 0x3007, 0x305a] {
            b.learn(0, cmd);
        }
        let mut kept = Kept::default();
        let shut = read_section(&mut b, &AbilitiesState::default(), &kept, "selection").unwrap();
        assert_eq!(shut["page_open"], false);
        assert_eq!(shut["cmd"], Value::Null);
        assert_eq!(shut["can_unlearn"], false);
        // the cursor on row 1, column 0 of three rows: the third ability
        let page = page_with(0, &[0x3006, 0x3007, 0x305a], (1, 0));
        let sel = read_section(&mut b, &page, &kept, "selection").unwrap();
        assert_eq!(sel["chr"], 0);
        assert_eq!(sel["cursor"], 2);
        assert_eq!(sel["cmd"], 0x305a);
        assert_eq!(sel["can_unlearn"], true);
        assert_eq!(sel["refuse"], Value::Null);
        unlearn(&mut b, &mut kept, 0, 0x305a).unwrap();
        unlearn(&mut b, &mut kept, 0, 0x3007).unwrap();
        let last = page_with(0, &[0x3006], (0, 0));
        assert_eq!(read_section(&mut b, &last, &kept, "selection").unwrap()["refuse"], REFUSE_LAST_IN_TAB);
        // an aeon on the page (never: the page shows members) is refused as not a party member
        let aeon = page_with(8, &[0x3006], (0, 0));
        assert_eq!(read_section(&mut b, &aeon, &kept, "selection").unwrap()["refuse"], REFUSE_OWNER);

        let me = read_section(&mut b, &AbilitiesState::default(), &kept, "character:0").unwrap();
        let tabs = me["tabs"].as_array().unwrap();
        let labels: Vec<&str> = tabs.iter().map(|t| t["label"].as_str().unwrap()).collect();
        assert_eq!(labels, vec!["skill", "special", "black", "white"]);
        assert_eq!(tabs[0]["total"], 3);
        assert_eq!(tabs[0]["learned"], 1);
        let unlearned = me["unlearned"].as_array().unwrap();
        assert_eq!(unlearned.len(), 2);
        assert_eq!(unlearned[0]["cmd"], 0x305a);
        assert_eq!(unlearned[0]["kept"], true);
        assert_eq!(unlearned[0]["can_learn"], true);
        assert_eq!(unlearned[0]["grid_taught"], true);
        assert_eq!(read_section(&mut b, &AbilitiesState::default(), &kept, "keep").unwrap()["keep"][0], json!([0x305a, 0x3007]));
        let one = read_section(&mut b, &AbilitiesState::default(), &kept, "command:0:12294").unwrap();
        assert_eq!(one["cmd"], 0x3006);
        assert_eq!(one["chr"], 0);
        assert_eq!(one["learned"], true);
        assert_eq!(one["refuse"], REFUSE_LAST_IN_TAB, "the tab's last learned ability");
        let gone = read_section(&mut b, &AbilitiesState::default(), &kept, "command:0:12378").unwrap();
        assert_eq!((gone["learned"].as_bool(), gone["can_learn"].as_bool()), (Some(false), Some(true)), "unlearned 0x305a");
        for bad in ["character:7", "character:x", "party", "command:7:12294", "command:0", "command:0:9", "command:0:x"] {
            assert!(read_section(&mut b, &AbilitiesState::default(), &kept, bad).is_err(), "{bad}");
        }
    }

    #[test]
    fn command_bit_matches_the_games_own_get_and_set() {
        let mut b = MemCurator::new();
        for chr in 0..18u8 {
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
                assert_eq!(b.mem.read::<u16>(addr) & mask, mask, "chr {chr} cmd {cmd:#x} set through MsSetSaveCommand");
                b.forget(chr, cmd);
                assert!(!learned(&mut b, chr, cmd));
            }
        }
        assert_eq!(command_bit(0, 0x2fff), None);
        assert_eq!(command_bit(0, 0x4000), None);
        // the shared words are the save block's own: Kimahri's first Rage is shared word 0 bit 8
        assert_eq!(command_bit(3, 0x3068), Some((SAVE_DATA_BASE + 0x3d6c, 0x0100)));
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
        let rec = |cmd: u16| commands.record(cmd & 0xfff).expect("command record").to_vec();
        let cmds = |kind: u8| list_commands(&entries, ListRef { kind, sub: 0 });

        // the Abilities page's four lists: 85 per-character commands, no overlaps
        let tabs = page_lists(&entries);
        let mut kinds: Vec<u8> = tabs.iter().map(|t| t.kind).collect();
        kinds.sort_unstable();
        assert_eq!(kinds, PAGE_KINDS.to_vec(), "the four tabs, in the game's own order");
        let (skills, special, black, white) = (cmds(0x40), cmds(0x41), cmds(0x44), cmds(0x45));
        assert_eq!((skills.len(), special.len(), black.len(), white.len()), (22, 22, 19, 22));
        let page: Vec<u16> = skills.iter().chain(&special).chain(&black).chain(&white).copied().collect();
        let mut unique = page.clone();
        unique.sort_unstable();
        unique.dedup();
        assert_eq!(unique.len(), page.len(), "no command is in two tabs");
        assert!(page.iter().all(|&c| (COMMAND_FIRST..SHARED_FIRST).contains(&c)), "page abilities are per-character");
        // no page command is an Overdrive: the Overdrive rule is a guard for edited data
        assert!(page.iter().all(|&c| rec(c)[0x26] == 0));
        // what the story and the battle menu need is on no tab
        for cmd in 0x3000..=0x3005 {
            assert!(!page.contains(&cmd), "basic command {cmd:#x} is on no tab");
        }
        for e in entries.iter().filter(|e| e.sub == 0x48) {
            assert!(!page.contains(&e.cmd), "fixed command {:#x} is on no tab", e.cmd);
        }
        // Kimahri's Ronso Rages are his own list, so off the page; the first two are his starting ones
        assert_eq!(list_commands(&entries, ListRef { kind: 3, sub: 0 }), (0x3068..=0x3073).collect::<Vec<u16>>());
        assert!(!page.contains(&0x3068) && is_starting_ronso_rage(0x3068) && is_starting_ronso_rage(0x3069));
        // every party member starts with something on the page the rules keep
        for chr in 0..PARTY {
            let words = importer.ply_save_learned(chr).expect("ply_save record");
            let start: Vec<u16> = page
                .iter()
                .copied()
                .filter(|&c| words[usize::from(c & 0xfff) >> 4] & (1 << (c & 0xf)) != 0)
                .collect();
            eprintln!("ability_curator: member {chr} starts with {} page abilities", start.len());
        }
    }

    #[test]
    fn grid_taught_is_what_a_sphere_grid_node_kind_teaches() {
        let Some(dir) = crate::test_support::game_dir("ability_curator::grid_taught_is_what_a_sphere_grid_node_kind_teaches")
        else {
            return;
        };
        let importer = ffx_import::Importer::open(&dir).expect("open game archive");
        // panel.bin: each node kind's record `+0x12` is the command its node teaches (`abmap_show_node_message`)
        let panel = ffx_kernel::Table::parse(
            &importer.read("ffx_ps2/ffx/master/new_uspc/battle/kernel/panel.bin").expect("read panel.bin"),
        )
        .expect("parse panel.bin");
        let taught: Vec<u16> = panel
            .ids()
            .filter_map(|k| panel.record(k))
            .filter(|r| r.len() >= 0x14)
            .map(|r| u16::from_le_bytes([r[0x12], r[0x13]]))
            .filter(|&c| c != 0)
            .collect();
        assert!(taught.len() > 40, "the grid teaches many commands: {}", taught.len());
        let curator = importer.grid_taught_commands().expect("panel.bin node kinds");
        let mut wrong = Vec::new();
        for cmd in COMMAND_FIRST..SHARED_FIRST {
            if curator.binary_search(&cmd).is_ok() != taught.contains(&cmd) {
                wrong.push(format!("{cmd:#x}"));
            }
        }
        assert!(wrong.is_empty(), "grid_taught disagrees with panel.bin for {wrong:?}");
    }
}
