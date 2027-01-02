//! Lane B601 (mp-save-borrow): a guest's own save during a shared battle.
//!
//! In a shared battle a guest's live save block (`g_SaveData`, 0x68c0 bytes) is the host's. Whatever wrote a
//! save then would put the host's progress over the guest's own game, so while the block is borrowed one native
//! flag refuses every save writer (this file's hooks, and `abi::saves` for FFXU's own saves). Only a finished
//! restore clears the flag: nothing in C# or Lua can. `docs/multiplayer-save-borrow.md` has the whole list.
//!
//! The game packs a save and writes its file at two different moments (`TkInitScene` packs the autosave, the
//! player's placement writes it; the save menu packs when it opens and writes when a row is chosen). A pack taken
//! while the block was borrowed must not reach a file after the restore either: [`Guard::tainted`] says that the
//! game's save buffer holds such a pack, and the writers stay refused until the game packs its own block again.

use std::sync::{Mutex, MutexGuard, PoisonError};

use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};
use serde_json::json;

/// `gNeedAutoSave`: a map entry packed an autosave that waits to be written.
const NEED_AUTO_SAVE: u32 = 0x023c_bebc;
/// `AutoSave_DebugSave(x)`: writes the waiting autosave; 0 written (the prompt shows), -1 not.
const AUTO_SAVE: u32 = 0x0064_7e10;
/// `SaveDataPreDebugSave(pack)`: copies the map entry's pack to the autosave's buffer.
const PRE_DEBUG_SAVE: u32 = 0x0064_84d0;
/// `debugSave(slot, buf, size)`: writes `NN.SAV`; 0 written, -1 not.
const DEBUG_SAVE: u32 = 0x0064_6df0;
/// `SaveDataManager_debugSave_Internal(size, buf)`: the autosave's file; its caller reads 0 as written.
const AUTOSAVE_WRITER: u32 = 0x006f_0510;
/// `SaveDataMachine_WriteFile(row)`: the save menu's slot, called every frame in the save machine's state 4.
const MENU_WRITER: u32 = 0x006f_0860;
/// `MenuSave_PackSave(out, save, slot)`.
const PACK_SAVE: u32 = 0x008b_3e60;
/// `g_SaveFileBuffer`: where the game packs what its own writers write.
const SAVE_FILE_BUFFER: u32 = 0x0159_7f70;
/// `g_SaveMachineState`; 6 is where Cancel in the save list goes (the menu closes).
const SAVE_MACHINE_STATE: u32 = 0x00ce_72e8;
const SAVE_MACHINE_CLOSE: u32 = 6;

/// What a refused save says to the player.
pub(crate) const REFUSED: &str = "Saving is off during a shared battle.";

/// Everything that can write a save, or that leads to one; and the edits of the live block that have no answer of
/// their own to refuse with ([`Writer::edits`]).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(crate) enum Writer {
    /// FFXU's own packs: Save anywhere, quick save, the save screen, the export, the autosave copies.
    Pack,
    NeedAutoSave,
    AutoSave,
    PreDebugSave,
    AutosaveFile,
    MenuSlot,
    DebugSave,
    /// The Esc menu's Change parameters: every item, every ability, the most gil (`crate::esc`).
    Boosters,
    /// The battle party and the self-checks' edits (`crate::game::Job::writes_save`).
    GameEdit,
}

impl Writer {
    #[cfg(test)]
    const ALL: [Self; 9] = [
        Self::Pack,
        Self::NeedAutoSave,
        Self::AutoSave,
        Self::PreDebugSave,
        Self::AutosaveFile,
        Self::MenuSlot,
        Self::DebugSave,
        Self::Boosters,
        Self::GameEdit,
    ];

    fn name(self) -> &'static str {
        match self {
            Self::Pack => "save pack (FFXU)",
            Self::NeedAutoSave => "gNeedAutoSave",
            Self::AutoSave => "AutoSave_DebugSave",
            Self::PreDebugSave => "SaveDataPreDebugSave",
            Self::AutosaveFile => "autosave file",
            Self::MenuSlot => "save menu slot",
            Self::DebugSave => "debugSave",
            Self::Boosters => "boosters (Esc menu)",
            Self::GameEdit => "battle party or self-check edit",
        }
    }

    /// Changes the live block and writes no file.
    fn edits(self) -> bool {
        matches!(self, Self::Boosters | Self::GameEdit)
    }

    /// What its refusal says to the player.
    fn text(self) -> &'static str {
        if self.edits() { NOT_WHILE_BORROWED } else { REFUSED }
    }

    fn bit(self) -> u16 {
        1 << self as u16
    }
}

/// The writer guard (apart from the game, so it can be tested).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct Guard {
    /// The live block is not the player's.
    borrowed: bool,
    /// The game's save buffer holds a pack of a borrowed block.
    tainted: bool,
    /// The writers refused in this shared battle ([`Writer::bit`]); each is logged once.
    refused: u16,
}

impl Guard {
    const CLEAR: Self = Self { borrowed: false, tainted: false, refused: 0 };

    /// A new shared battle: its refusals are logged again.
    fn borrow(&mut self) {
        self.borrowed = true;
        self.refused = 0;
    }

    /// Whether `writer` is refused now, and whether that is its first refusal in this battle.
    fn refuse(&mut self, writer: Writer) -> (bool, bool) {
        // FFXU packs the live block itself, so an old pack in the game's buffer is nothing to it, nor to an edit.
        let refused = self.borrowed || (self.tainted && writer != Writer::Pack && !writer.edits());
        let first = refused && self.refused & writer.bit() == 0;
        if refused {
            self.refused |= writer.bit();
        }
        (refused, first)
    }

    /// The game packed the live block; `buffer`: into the buffer its writers write. Only a pack of the player's
    /// own block there takes the mark away.
    fn packed(&mut self, buffer: bool) {
        if self.borrowed {
            self.tainted = true;
        } else if buffer {
            self.tainted = false;
        }
    }
}

static GUARD: Mutex<Guard> = Mutex::new(Guard::CLEAR);

fn guard() -> MutexGuard<'static, Guard> {
    GUARD.lock().unwrap_or_else(PoisonError::into_inner)
}

/// What an edit of the live block says while it is borrowed: it would change the host's game in this battle and be
/// gone with the restore. For the player.
pub(crate) const NOT_WHILE_BORROWED: &str = "Not during a shared multiplayer battle.";

/// Whether the live block is borrowed.
pub(crate) fn borrowed() -> bool {
    guard().borrowed
}

/// Lane B611 (mp-battle-api): whether the live block is borrowed for a battle that is still to come. No other game's battle
/// starts without this (`battle_sync::drive`): the player's own block is in native memory then, and goes back at every
/// end. A borrow that a battle was fought on, or that is asked to end, is the last battle's and does not count.
pub(crate) fn lent() -> bool {
    borrowed() && held().as_ref().is_some_and(|h| !h.battled() && h.asked.is_none())
}

/// What the frontend has not been told yet, oldest first.
static EVENTS: Mutex<Vec<serde_json::Value>> = Mutex::new(Vec::new());

fn events() -> MutexGuard<'static, Vec<serde_json::Value>> {
    EVENTS.lock().unwrap_or_else(PoisonError::into_inner)
}

/// The events since the last call as a JSON array; `take` gets the text and says whether it could keep it (the
/// events stay otherwise). `None` when there are none.
pub(crate) fn take_events<R>(take: impl FnOnce(&str) -> (bool, R)) -> Option<R> {
    let mut held = events();
    if held.is_empty() {
        return None;
    }
    let (kept, r) = take(&serde_json::Value::Array(held.clone()).to_string());
    if kept {
        held.clear();
    }
    Some(r)
}

/// Whether `writer` must not write now; its first refusal in a battle is logged and told to the frontend.
pub(crate) fn refuses(writer: Writer) -> bool {
    let (refused, first) = guard().refuse(writer);
    if first {
        ffx_host::log::note(&format!("ffx save-borrow: refused {}", writer.name()));
        events().push(json!({"kind": "refused", "writer": writer.name(), "text": writer.text()}));
    }
    refused
}

/// Hooks every writer. After `guard::register`, so that a refusal comes before its backup of the slot.
pub(crate) fn register(table: &mut Table) {
    assert!(table.chain(AUTO_SAVE, Link::Rust(auto_save)));
    assert!(table.chain(PRE_DEBUG_SAVE, Link::Rust(pre_debug_save)));
    assert!(table.chain(DEBUG_SAVE, Link::Rust(debug_save)));
    assert!(table.chain(AUTOSAVE_WRITER, Link::Rust(autosave_file)));
    assert!(table.chain(MENU_WRITER, Link::Rust(menu_slot)));
    assert!(table.chain(PACK_SAVE, Link::Rust(pack_save)));
    assert!(table.chain(BATTLE_END, Link::Rust(battle_end)));
    assert!(table.chain(JUMP_GAME_OVER, Link::Rust(jump_game_over)));
    assert!(table.chain(JUMP_TO_LOADED, Link::Rust(jump_to_loaded)));
}

fn auto_save(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if refuses(Writer::AutoSave) {
        return Ret::eax(u32::MAX);
    }
    next.call(exec, args)
}

fn pre_debug_save(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if refuses(Writer::PreDebugSave) {
        return Ret::eax(0);
    }
    next.call(exec, args)
}

fn debug_save(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if refuses(Writer::DebugSave) {
        return Ret::eax(u32::MAX);
    }
    next.call(exec, args)
}

fn autosave_file(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if refuses(Writer::AutosaveFile) {
        return Ret::eax(1);
    }
    next.call(exec, args)
}

fn menu_slot(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if refuses(Writer::MenuSlot) {
        // The machine would call again every frame: it closes the menu instead, as Cancel does.
        exec.mem().write(SAVE_MACHINE_STATE, SAVE_MACHINE_CLOSE);
        return Ret::eax(0);
    }
    next.call(exec, args)
}

fn pack_save(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    // FFXU's own packs go to scratch memory and say nothing about the game's buffer.
    guard().packed(args.arg(Conv::Cdecl, 0) == SAVE_FILE_BUFFER);
    next.call(exec, args)
}

// ---- borrow and restore ----------------------------------------------------------------------------------------

/// `g_SaveData` and its size: the block a shared battle's Start carries.
const SAVE: u32 = crate::cheats::SAVE_DATA_BASE;
pub(crate) const SIZE: usize = 0x68c0;
/// The config word (`g_SaveMenu`). Bits 14-15 are the sphere grid's kind, which belongs to the grid in the block.
const CONFIG: usize = 0x3d0c;
const GRID_KIND: u32 = 0xc000;
/// `g_SaveChrNames`: 18 names of 20 bytes.
const NAMES: std::ops::Range<usize> = 0x634c..0x64b4;
const GIL: usize = 0x3d48;
const GIL_MAX: u32 = 999_999_999;
const ITEM_IDS: usize = 0x3ecc;
const ITEM_COUNTS: usize = 0x40cc;
const ITEM_SLOTS: usize = 0x70;
/// A bit per item ever obtained: halfword `(id & 0xfff) >> 4`, bit `id & 0xf`.
const ITEM_OBTAINED: u32 = 0x41cc;
/// `ply_save`: records of 0x94 bytes; flag 0x01 can be in the party now, 0x10 has joined. Only 0x10 is paid, as in
/// the desktop mod's rule: a character lent to the party for a scene has no lasting place in the player's save.
const PLY: usize = 0x55cc;
const PLY_SIZE: usize = 0x94;
const PLY_FLAGS: usize = 0x2c;
const PLY_JOINED: u8 = 0x10;
/// Everyone with an AP counter in a battle, and those of them who earn any (Tidus to Rikku).
const ACTORS: usize = 18;
const MEMBERS: usize = crate::cheats::MEMBERS as usize;

/// `AtelBattleEndCallback(kind, scene, map, how)`: the battle has written the live block and is freed.
const BATTLE_END: u32 = 0x0086_1160;
/// `AtelJumpGameOver()`: to the title, after a lost battle or by "Quit to Start Screen".
const JUMP_GAME_OVER: u32 = 0x0086_da10;
/// `TkMenuJumpToLoadedScene()`: copies a loaded save over the live block (the game's loads and FFXU's).
const JUMP_TO_LOADED: u32 = 0x008b_4ec0;
/// `MsSetItemWindow()`: the battle's item lists from the block's items.
const SET_ITEM_WINDOW: u32 = 0x0079_06a0;
/// `g_BtlCountsBattle`: who gets a row in the results; the AP each has earned.
const COUNTS: u32 = 0x0231_0ea0;
const AP: u32 = 0x0231_0f20;
/// `g_TkMenuMainActiveMask`'s results screen, and the high half of the menu word that asks for one (`0x40010002`, or a
/// script's own `0x4001....`).
const RESULTS: u32 = 0x20000;
const RESULTS_ASKED: u32 = 0x4001;
/// The results screen's own words: its state, the gil it has still to pay, "the gear does not fit".
const RESULTS_STATE: u32 = 0x0186_9f08;
const RESULTS_GIL_LEFT: u32 = 0x0186_9f14;
const RESULTS_GEAR_LEFT: u32 = 0x0186_a184;
/// The states of its gear list, and the one that leaves the list.
const RESULTS_GEAR_LIST: std::ops::RangeInclusive<u32> = 0x1c..=0x29;
const RESULTS_GEAR_LEAVE: u32 = 0x2a;

/// What of the player's own a borrow leaves in place.
pub(crate) const KEEP_CONFIG: u32 = 1;
pub(crate) const KEEP_NAMES: u32 = 2;

/// Free roam this long with unpaid gains: no results screen comes.
const ROAM_UPDATES: u32 = 30;
/// The longest wait for a results screen after a battle.
const RESULTS_UPDATES: u32 = 600;
/// Free roam this long and no battle began: whoever borrowed the block is gone.
const NO_BATTLE_UPDATES: u32 = 900;

fn u32_at(block: &[u8], at: usize) -> u32 {
    block.get(at..at + 4).and_then(|b| b.try_into().ok()).map_or(0, u32::from_le_bytes)
}

/// The block a shared battle runs on: the host's, with what `keep` names of the player's own.
fn merge(own: &[u8], host: &[u8], keep: u32) -> Vec<u8> {
    let mut out = host.to_vec();
    if keep & KEEP_CONFIG != 0 {
        let word = (u32_at(own, CONFIG) & !GRID_KIND) | (u32_at(host, CONFIG) & GRID_KIND);
        out[CONFIG..CONFIG + 4].copy_from_slice(&word.to_le_bytes());
    }
    if keep & KEEP_NAMES != 0 {
        out[NAMES].copy_from_slice(&own[NAMES]);
    }
    out
}

/// The player's own block as it goes back. The one exception to "byte for byte": when the player is in another
/// room than at the borrow, the event record's place (map, entrance, return point) stays a place the player's
/// game wrote (`place`), or the save would name a room the player is not in. `place` is that snapshot, never the
/// host block on a first borrow.
fn own_block(own: &[u8], place: &[u8], room_changed: bool) -> Vec<u8> {
    let mut out = own.to_vec();
    if room_changed {
        let mut keep = |r: std::ops::Range<usize>| out[r.clone()].copy_from_slice(&place[r]);
        keep(0x00..0x10);
        keep(0xc0..0xd0);
        if place[0xba..0xbc] == place[0x00..0x02] {
            keep(0xa8..0xac);
            keep(0xb8..0xbc);
        }
    }
    out
}

/// A first borrow has no snapshot of the guest's place. The live block is the host's event record: copy none of it.
/// Write only the room the player stands in now (`g_CurrentMapNo`). The entrance stays the guest's own — there is
/// no live entrance that is not a byte of the host block.
fn own_block_room(own: &[u8], map: u32) -> Vec<u8> {
    let mut out = own.to_vec();
    let room = u16::try_from(map).unwrap_or(0);
    out[0..2].copy_from_slice(&room.to_le_bytes());
    out
}

/// The block that goes back. `here` is the guest's place in `map`, when a second borrow kept one. Without it, and
/// the room changed, the host block's event-record header is not the guest's place.
fn restored(own: &[u8], here: Option<&(u32, Vec<u8>)>, live: &[u8], map: u32, moved: bool) -> Vec<u8> {
    if !moved {
        return own.to_vec();
    }
    match here {
        Some(here) if here.0 == map => own_block(own, &here.1, true),
        Some(_) => own_block(own, live, true),
        None => own_block_room(own, map),
    }
}

/// What a guest takes home.
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub(crate) struct Spoils {
    pub(crate) gil: u32,
    pub(crate) items: Vec<(u16, u8)>,
    pub(crate) ap: [u32; ACTORS],
}

impl Spoils {
    /// Checks spoils from outside.
    pub(crate) fn check(&self) -> Result<(), String> {
        use crate::cheats::{ITEM_ID_MAX, ITEM_ID_MIN, ITEM_MAX_COUNT, MAX_AMOUNT};
        if self.gil > GIL_MAX {
            return Err(format!("spoils: at most {GIL_MAX} gil"));
        }
        if self.items.len() > ITEM_SLOTS {
            return Err(format!("spoils: at most {ITEM_SLOTS} items"));
        }
        for &(id, count) in &self.items {
            if !(ITEM_ID_MIN..=ITEM_ID_MAX).contains(&u32::from(id)) {
                return Err(format!("spoils: no such item (id 0x{id:x})"));
            }
            if count == 0 || u32::from(count) > ITEM_MAX_COUNT {
                return Err(format!("spoils: 1 to {ITEM_MAX_COUNT} of an item"));
            }
        }
        if self.ap.iter().any(|&n| n > MAX_AMOUNT) {
            return Err(format!("spoils: at most {MAX_AMOUNT} AP each"));
        }
        if self.ap[MEMBERS..].iter().any(|&n| n != 0) {
            return Err("spoils: AP go to the seven party members only".into());
        }
        Ok(())
    }
}

/// How many of each item a block holds.
fn items(block: &[u8]) -> std::collections::BTreeMap<u16, u32> {
    let mut out = std::collections::BTreeMap::new();
    for i in 0..ITEM_SLOTS {
        let id = u16::from_le_bytes([block[ITEM_IDS + 2 * i], block[ITEM_IDS + 2 * i + 1]]);
        let count = block[ITEM_COUNTS + i];
        if count != 0 && (crate::cheats::ITEM_ID_MIN..=crate::cheats::ITEM_ID_MAX).contains(&u32::from(id)) {
            *out.entry(id).or_default() += u32::from(count);
        }
    }
    out
}

/// What a won battle brought a guest who commanded the characters in `commanded` (a bit each): gil and items the
/// block has more than at the borrow, and those characters' AP, less what an older battle had left unpaid
/// (`unpaid`). Nothing for a guest who commanded nobody.
fn measure(start: &[u8], live: &[u8], unpaid: &[u32; ACTORS], ap: &[u32; ACTORS], commanded: u32) -> Spoils {
    if commanded == 0 {
        return Spoils::default();
    }
    let before = items(start);
    let mut out = Spoils {
        gil: u32_at(live, GIL).saturating_sub(u32_at(start, GIL)).min(GIL_MAX),
        ..Spoils::default()
    };
    for (id, count) in items(live) {
        let gain = count.saturating_sub(before.get(&id).copied().unwrap_or(0)).min(99);
        if gain != 0 {
            out.items.push((id, gain.to_le_bytes()[0]));
        }
    }
    for (chr, (n, old)) in ap.iter().zip(unpaid).enumerate().take(MEMBERS) {
        if commanded >> chr & 1 != 0 {
            out.ap[chr] = n.saturating_sub(*old).min(crate::cheats::MAX_AMOUNT);
        }
    }
    out
}

/// What the frontend asked for; served once the battle has let go of the block.
#[derive(Debug, Clone, PartialEq, Eq)]
enum Asked {
    Abort,
    Restore(Spoils),
}

/// A borrowed block.
#[derive(Debug, Clone)]
struct Held {
    /// The player's own block, whole.
    own: Vec<u8>,
    /// What was written over it.
    start: Vec<u8>,
    /// `g_CurrentMapNo` at the (first) borrow.
    room: u32,
    /// The room of a second borrow, when it is another one, and the live block before it: that borrow wrote the
    /// host's place over the player's. Until the player leaves the room.
    here: Option<(u32, Vec<u8>)>,
    /// The game's AP counters at the (first) borrow: a battle's start does not clear them.
    unpaid: [u32; ACTORS],
    /// The characters this player commanded, a bit each.
    commanded: u32,
    /// How the battle ended (`AtelBattleEndCallback`'s `how`) and the AP earned, before the results pay them out.
    ended: Option<(u32, [u32; ACTORS])>,
    asked: Option<Asked>,
    /// A battle ran since the borrow.
    fought: bool,
    /// The results screen came after it.
    results: bool,
    /// Updates since the battle (or the borrow), and those of free roam in a row.
    updates: u32,
    roam: u32,
    /// The update last counted in both ([`Held::again`]).
    counted: Option<u32>,
}

/// What of the game decides when the block can go back.
#[derive(Debug, Clone, Copy, Default)]
struct Facts {
    battle: bool,
    jump: bool,
    /// The results screen is up or asked for.
    results: bool,
    /// A game screen may hold a copy of the block ([`screen`]).
    screen: bool,
    /// The battle's gains wait for a results screen.
    gains: bool,
    roam: bool,
    /// Another look in an update that was counted already: the waits do not grow by it.
    again: bool,
}

impl Held {
    fn new(own: Vec<u8>, start: Vec<u8>, room: u32) -> Self {
        Self {
            own,
            start,
            room,
            here: None,
            unpaid: [0; ACTORS],
            commanded: 0,
            ended: None,
            asked: None,
            fought: false,
            results: false,
            updates: 0,
            roam: 0,
            counted: None,
        }
    }

    /// Whether `update` (the frame boundaries so far) was looked at before. The hook that brings [`observe`] here,
    /// `TrophyGetError`, runs in the game's update and again in its draw.
    fn again(&mut self, update: u32) -> bool {
        self.counted.replace(update) == Some(update)
    }

    /// The hold after a borrow in `room` over the block `live`: a new one, or the one there was (`first`), whose
    /// copy, room and commanded characters stay. Only the block it runs on and the wait for a battle start again.
    fn borrowed(first: Option<Self>, live: Vec<u8>, room: u32, host: &[u8], keep: u32) -> Self {
        let Some(h) = first else {
            let start = merge(&live, host, keep);
            return Self::new(live, start, room);
        };
        let here = match h.here {
            _ if room == h.room => None,
            Some(here) if here.0 == room => Some(here),
            _ => Some((room, live)),
        };
        let start = merge(&h.own, host, keep);
        Self { here, unpaid: h.unpaid, commanded: h.commanded, ..Self::new(h.own, start, h.room) }
    }

    /// The block whose place is the player's in `map`. A test of the second-borrow snapshot; [`restored`] is what
    /// a restore writes.
    #[cfg(test)]
    fn place<'a>(&'a self, map: u32, live: &'a [u8]) -> &'a [u8] {
        self.here.as_ref().filter(|here| here.0 == map).map_or(live, |here| &here.1)
    }

    /// Each look: whether the block goes back now. The waits count updates, however many looks one has. Never while a
    /// battle runs (its end writes the block), the results pay, a game screen is open (it may write its copy when it
    /// closes), or a room change is queued.
    fn due(&mut self, f: Facts) -> bool {
        if f.battle {
            (self.fought, self.results, self.updates, self.roam) = (true, false, 0, 0);
            return false;
        }
        let one = u32::from(!f.again);
        self.updates = self.updates.saturating_add(one);
        self.roam = if f.roam { self.roam.saturating_add(one) } else { 0 };
        if f.results {
            self.results = true;
            return false;
        }
        if f.jump || f.screen {
            return false;
        }
        if !self.battled() {
            // Nothing was fought on it: gains still in memory are an older battle's.
            return self.asked.is_some() || self.roam >= NO_BATTLE_UPDATES;
        }
        !f.gains || self.results || self.roam >= ROAM_UPDATES || self.updates >= RESULTS_UPDATES
    }

    /// What the frontend asks for. An abort after the battle's end changes nothing: the block goes back by itself once
    /// the results are closed, with what was won while the battle was shared.
    fn ask(&mut self, asked: Asked) {
        if asked != Asked::Abort || self.ended.is_none() {
            self.asked = Some(asked);
        }
    }

    /// Whether a battle was fought on the borrowed block.
    fn battled(&self) -> bool {
        self.fought || self.ended.is_some()
    }

    /// The quit's restore: no game code can run any more.
    fn give_back(&self, arena: &ffx_host::arena::Arena) {
        arena.write_bytes(SAVE, &self.own);
    }

    /// Why the block goes back, for the log and the frontend.
    fn exit(&self) -> &'static str {
        match (&self.asked, self.ended) {
            (Some(Asked::Abort), _) => "abort",
            (Some(Asked::Restore(_)), _) => "restore",
            (None, Some((2 | 4, _))) => "win",
            (None, Some((3 | 5, _))) => "flee",
            (None, Some((1, _))) => "lost",
            (None, Some(_)) => "reset",
            (None, None) if self.fought => "ended",
            (None, None) => "no battle",
        }
    }

    fn spoils(&self, live: &[u8]) -> Spoils {
        match (&self.asked, self.ended) {
            (Some(Asked::Restore(s)), _) => s.clone(),
            (None, Some((2 | 4, ap))) => {
                // The game pays AP on its results screen only.
                let ap = if self.results { ap } else { [0; ACTORS] };
                measure(&self.start, live, &self.unpaid, &ap, self.commanded)
            }
            _ => Spoils::default(),
        }
    }
}

static HELD: Mutex<Option<Held>> = Mutex::new(None);

fn held() -> MutexGuard<'static, Option<Held>> {
    HELD.lock().unwrap_or_else(PoisonError::into_inner)
}

/// A borrow ended by a developer save, whose gains [`observe`] has to clear ([`replaced`] cannot reach the game):
/// whether a battle was seen on it. Stays while that battle runs.
static LEFT_GAINS: Mutex<Option<bool>> = Mutex::new(None);

fn left_gains() -> MutexGuard<'static, Option<bool>> {
    LEFT_GAINS.lock().unwrap_or_else(PoisonError::into_inner)
}

/// Nothing of a shared battle is left to be paid: the reward record (who counts, AP, gil, items, gear) is empty, and a
/// results screen that is up already pays no more. `MsBtlGetInit` (`0x00798b60`) is one clear of the record and calls
/// nothing, so it may run anywhere, inside a game call or with the battle still up; a battle that goes on earns again.
/// The game's own way to the title (`AtelJumpGameOver`) calls it too.
fn clear_gains(exec: &Exec) {
    let mut mem = exec.mem();
    ffx_battle::init::bridge::ms_btl_get_init(&mut mem);
    if mem.read::<u32>(crate::map_jump::MENU_ACTIVE_MASK) & RESULTS != 0 {
        mem.write(RESULTS_GIL_LEFT, 0u32);
        mem.write(RESULTS_GEAR_LEFT, 0u32);
        if RESULTS_GEAR_LIST.contains(&mem.read(RESULTS_STATE)) {
            mem.write(RESULTS_STATE, RESULTS_GEAR_LEAVE);
        }
    }
}

/// Clears what a developer save left ([`LEFT_GAINS`]).
fn serve_left_gains(exec: &Exec) {
    let mut left = left_gains();
    let Some(seen) = *left else {
        return;
    };
    // A battle that began since the last update was the shared one too.
    let on = battle(exec);
    if seen || on {
        clear_gains(exec);
    }
    *left = on.then_some(true);
}

fn read_block(exec: &Exec) -> Vec<u8> {
    let mut out = vec![0; SIZE];
    exec.mem().read_bytes(SAVE, &mut out);
    out
}

fn battle(exec: &Exec) -> bool {
    use crate::map_jump::{BATTLE, BATTLE_PENDING};
    let mem = exec.mem();
    mem.read::<u8>(BATTLE) != 0 || mem.read::<u8>(BATTLE_PENDING) != 0
}

/// Whether a game screen is open or asked for that may hold a copy of the block and write it back. The sphere grid
/// does: it works on its own nodes and `AbmapStoreSave` (`0x00a5bb70`) copies them into the block when it is left.
/// Any menu counts, whatever it keeps: a restore under one would mix two players' data on the screen. Not at the
/// title, where no screen of the game that was left can run its quit handler any more.
fn screen(exec: &Exec) -> bool {
    use crate::map_jump::{CURRENT_MAP, MENU_ACTIVE_MASK, MENU_RESERVE, TITLE_MAP};
    let mem = exec.mem();
    mem.read::<u32>(CURRENT_MAP) != TITLE_MAP
        && (mem.read::<u32>(MENU_ACTIVE_MASK) != 0
            || mem.read::<u32>(MENU_RESERVE) != u32::MAX
            || mem.read::<u32>(crate::save_editor::SPHERE_GRID_RUNNING) != 0)
}

/// Why the block cannot be borrowed now: something writes or replaces it.
fn borrow_refusal(exec: &Exec) -> Option<&'static str> {
    use crate::map_jump::{ATTRACT_MAP, CURRENT_MAP, JUMP_REQUEST, OPENING_MAP, TITLE_MAP};
    const SAVE_SCREEN_STATE: u32 = 0x00cc_b994;
    let mem = exec.mem();
    if [0, TITLE_MAP, OPENING_MAP, ATTRACT_MAP].contains(&mem.read::<u32>(CURRENT_MAP)) {
        return Some("no game is loaded");
    }
    if battle(exec) {
        return Some("a battle runs");
    }
    if held().as_ref().is_some_and(|h| h.fought || h.ended.is_some() || h.asked.is_some()) {
        return Some("the last shared battle is not over yet");
    }
    if mem.read::<u32>(JUMP_REQUEST) != 0 {
        return Some("the map is changing");
    }
    // The player's own autosave: [`observe`] would drop it.
    if mem.read::<u32>(NEED_AUTO_SAVE) != 0 {
        return Some("Saving, try again in a moment.");
    }
    if let Some(why) = crate::abi::saves::transfer_pending() {
        return Some(why);
    }
    if matches!(mem.read::<u32>(SAVE_MACHINE_STATE), 1..=6 | 0xb..=0x11 | 0x15..=0x1b)
        || mem.read::<u32>(SAVE_SCREEN_STATE) != 0
    {
        return Some("the save screen is open");
    }
    if screen(exec) {
        return Some("a menu is open");
    }
    None
}

/// Writes `block` over the live one and has the game work the records out of it again (the sphere grid's totals).
/// That call writes into the block, so the block is written twice.
fn write_block(exec: &mut Exec, block: &[u8]) -> Result<(), String> {
    exec.mem().write_bytes(SAVE, block);
    let rebuilt = exec.call_cdecl(crate::devboot::EI_ABM_PARA_GET, &[]);
    exec.mem().write_bytes(SAVE, block);
    rebuilt.map_err(|e| format!("eiAbmParaGet: {e}"))?;
    exec.call_cdecl(SET_ITEM_WINDOW, &[]).map(|_| ()).map_err(|e| format!("MsSetItemWindow: {e}"))
}

/// The boundary job: the player's own block into native memory, the host's over it, the guard on. A second borrow
/// before the battle keeps the first one's facts: the player's own block, the room and the commanded characters.
pub(crate) fn borrow(exec: &mut Exec, host: &[u8], keep: u32) -> Result<String, String> {
    if host.len() != SIZE {
        return Err(format!("save borrow refused: the block must be {SIZE} bytes"));
    }
    if let Some(why) = borrow_refusal(exec) {
        // lane B611: who asked waits for the answer, and the request results have another reader
        events().push(json!({"kind": "not_borrowed", "text": why}));
        return Err(format!("save borrow refused: {why}"));
    }
    let room = exec.mem().read::<u32>(crate::map_jump::CURRENT_MAP);
    let first = held().clone();
    let new = first.is_none();
    let mut h = Held::borrowed(first, read_block(exec), room, host, keep);
    if new {
        h.unpaid = exec.mem().read(AP);
    }
    let (own, start) = (h.own.clone(), h.start.clone());
    // The copy and the guard come before the first foreign byte.
    *held() = Some(h);
    guard().borrow();
    if let Err(e) = write_block(exec, &start) {
        if new {
            exec.mem().write_bytes(SAVE, &own);
            *held() = None;
            guard().borrowed = false;
        } else {
            // The frontend was told of the first borrow: this is its end, and the player may be in another room.
            put_back(exec, |_| "failed", true);
        }
        events().push(json!({"kind": "not_borrowed", "text": e})); // lane B611: every borrow asked for gets one answer
        return Err(format!("save borrow failed: {e}"));
    }
    ffx_host::log::note("ffx save-borrow: borrowed");
    events().push(json!({"kind": "borrowed"}));
    Ok("save borrow: the live block is the host's".into())
}

/// The boundary job: the characters this player commands, a bit each; they add up. In the borrow's own queue, so
/// one asked for right after the borrow finds it.
pub(crate) fn commanded(mask: u32) -> Result<String, String> {
    let Some(()) = held().as_mut().map(|h| h.commanded |= mask) else {
        return Err("save commanded refused: nothing is borrowed".into());
    };
    Ok(format!("save commanded: {mask:#x}"))
}

fn ask(exec: &mut Exec, asked: Asked) -> bool {
    let Some(()) = held().as_mut().map(|h| h.ask(asked)) else {
        return false;
    };
    serve(exec);
    true
}

/// What a restore that cannot be served yet waits for.
fn waits(exec: &Exec) -> &'static str {
    if battle(exec) { "waits for the battle to end" } else { "waits for the game to let go of the block" }
}

/// The boundary job: the player's own block back as soon as the game lets go of it, without spoils unless its battle
/// was won already.
pub(crate) fn abort(exec: &mut Exec) -> Result<String, String> {
    if !ask(exec, Asked::Abort) {
        return Ok("save abort: nothing is borrowed".into());
    }
    Ok(format!("save abort: {}", if borrowed() { waits(exec) } else { "the player's own block is back" }))
}

/// The boundary job: the player's own block back and `spoils` paid into it, as soon as the game lets go of it.
pub(crate) fn restore(exec: &mut Exec, spoils: Spoils) -> Result<String, String> {
    if !ask(exec, Asked::Restore(spoils)) {
        return Err("save restore refused: nothing is borrowed".into());
    }
    Ok(format!("save restore: {}", if borrowed() { waits(exec) } else { "the player's own block is back" }))
}

/// Each look while the block is borrowed: puts it back when it is due.
fn serve(exec: &mut Exec) {
    use crate::map_jump::{JUMP_REQUEST, MENU_ACTIVE_MASK, MENU_RESERVE};
    let facts = {
        let mem = exec.mem();
        Facts {
            battle: battle(exec),
            jump: mem.read::<u32>(JUMP_REQUEST) != 0,
            results: mem.read::<u32>(MENU_ACTIVE_MASK) & RESULTS != 0
                || mem.read::<u32>(MENU_RESERVE) >> 16 == RESULTS_ASKED,
            screen: screen(exec),
            gains: mem.read::<[u8; 8]>(COUNTS) != [0; 8],
            roam: crate::abi::saves::roaming(),
            again: false,
        }
    };
    let update = exec.shared().clock.frame();
    let map = exec.mem().read::<u32>(crate::map_jump::CURRENT_MAP);
    let due = held().as_mut().is_some_and(|h| {
        h.here.take_if(|here| here.0 != map);
        let again = h.again(update);
        h.due(Facts { again, ..facts })
    });
    if due {
        put_back(exec, Held::exit, true);
    }
}

/// Writes the player's own block over the live one and only then lets go of the copy: whatever fails before
/// `release` leaves the hold and the guard as they were, and whatever fails after it finds the block back.
fn hand_over(exec: &Exec, own: &[u8], release: impl FnOnce()) {
    exec.mem().write_bytes(SAVE, own);
    release();
}

/// Puts the player's own block back and takes the guard off, when one is held; `exit` names why. `field`: the game
/// goes on in the field, so its tables follow the block and spoils are paid; else the block is about to be left or
/// replaced. Whichever: what a shared battle earned is not paid by the game after this.
fn put_back(exec: &mut Exec, exit: impl FnOnce(&Held) -> &'static str, field: bool) {
    let Some(h) = held().clone() else {
        return;
    };
    let exit = exit(&h);
    let live = read_block(exec);
    let map = exec.mem().read::<u32>(crate::map_jump::CURRENT_MAP);
    let moved = field && map != h.room && map != 0 && map != crate::map_jump::TITLE_MAP;
    let own = restored(&h.own, h.here.as_ref(), &live, map, moved);
    let spoils = if field { h.spoils(&live) } else { Spoils::default() };
    hand_over(exec, &own, || {
        *held() = None;
        guard().borrowed = false;
    });
    let mut errors = Vec::new();
    if field {
        errors.extend(write_block(exec, &own).err());
    }
    // Gains in memory without a shared battle are the player's own: their results are still to come.
    if h.battled() {
        clear_gains(exec);
    }
    // Read back before the spoils: how far the live block is from the player's own.
    let differs = read_block(exec).iter().zip(&h.own).filter(|(a, b)| a != b).count();
    let paid = if field { pay(exec, &h.own, &spoils, &mut errors) } else { json!({}) };
    ffx_host::log::note(&format!("ffx save-borrow: restored ({exit}), {differs} bytes differ"));
    for e in &errors {
        ffx_host::log::note(&format!("ffx save-borrow: {e}"));
    }
    events().push(json!({
        "kind": "restored", "exit": exit, "differs": differs, "room_changed": moved, "spoils": paid, "errors": errors,
    }));
}

/// The live block's AP, paid by the game's own routine.
struct LiveAp<'a>(&'a mut Exec);

impl LiveAp<'_> {
    fn at(chr: u32, field: u32) -> u32 {
        SAVE + 0x55cc + 0x94 * chr + field
    }
}

impl crate::cheats::ApSave for LiveAp<'_> {
    fn level(&mut self, chr: u32) -> u8 {
        self.0.mem().read(Self::at(chr, 0x3b))
    }
    fn ap(&mut self, chr: u32) -> u32 {
        self.0.mem().read(Self::at(chr, 0x18))
    }
    fn total(&mut self, chr: u32) -> u32 {
        self.0.mem().read(Self::at(chr, 0x14))
    }
    fn next(&mut self, chr: u32) -> i32 {
        ffx_battle::menu::bridge::ms_get_next_ap(&mut self.0.mem(), chr.cast_signed())
    }
    fn add(&mut self, chr: u32, n: u32) -> Result<(), String> {
        let done = self.0.call_cdecl(crate::cheats::MS_SAVE_ADD_AP, &[chr, n]);
        done.map(|_| ()).map_err(|e| format!("MsSaveAddAP: {e}"))
    }
}

/// Whether character `chr` has joined in `own`.
fn joined(own: &[u8], chr: usize) -> bool {
    own[PLY + PLY_SIZE * chr + PLY_FLAGS] & PLY_JOINED != 0
}

/// Pays `spoils` into the player's own block, which is live again; what was really added.
fn pay(exec: &mut Exec, own: &[u8], spoils: &Spoils, errors: &mut Vec<String>) -> serde_json::Value {
    let gil = u32_at(own, GIL);
    let sum = gil.saturating_add(spoils.gil).min(GIL_MAX).max(gil);
    if sum != gil {
        exec.mem().write(SAVE + 0x3d48, sum);
    }
    let mut items_paid = Vec::new();
    for &(id, count) in &spoils.items {
        let had = items(&read_block(exec)).get(&id).copied().unwrap_or(0);
        match exec.call_cdecl(crate::cheats::MS_SAVE_ITEM_USE, &[u32::from(id), u32::from(count)]) {
            Ok(0) => {
                // The routine marks an item as obtained only where a stack grew; a new one counts too.
                let at = SAVE + ITEM_OBTAINED + 2 * (u32::from(id & 0xfff) >> 4);
                let bits = exec.mem().read::<u16>(at);
                exec.mem().write(at, bits | 1 << (id & 0xf));
                let has = items(&read_block(exec)).get(&id).copied().unwrap_or(0);
                items_paid.push([u32::from(id), has.saturating_sub(had)]);
            }
            Ok(_) => errors.push(format!("no room for item 0x{id:x}")),
            Err(e) => errors.push(format!("MsSaveItemUse: {e}")),
        }
    }
    let mut ap_paid = Vec::new();
    for (chr, &n) in (0u32..).zip(&spoils.ap).take(MEMBERS) {
        if n != 0 && joined(own, chr as usize) {
            match crate::cheats::grant(&mut LiveAp(exec), chr, n) {
                Ok(g) => ap_paid.push([chr, g.added]),
                Err(e) => errors.push(e),
            }
        }
    }
    json!({"gil": sum - gil, "items": items_paid, "ap": ap_paid})
}

fn battle_end(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if let Some(h) = held().as_mut() {
        h.ended = Some((args.arg(Conv::Cdecl, 3), exec.mem().read(AP)));
    }
    // The end of a battle that a developer save took the borrow from: before its results are asked for.
    if left_gains().is_some() {
        clear_gains(exec);
    }
    next.call(exec, args)
}

/// To the title: the player's own block is back before the jump. Not while a battle runs, whose end would write
/// the host's party over it; the title's first updates do it then ([`serve`]). An open sphere grid does not hold it
/// up, here or in [`jump_to_loaded`]: its quit handler, which calls `AbmapStoreSave` (`0x00a5bb70`), cannot run
/// after either. This jump drops the screen; a queued load leaves it open but deaf to input.
fn jump_game_over(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    let ready = held().as_ref().is_some_and(|h| h.ended.is_some()) || !battle(exec);
    if ready {
        put_back(exec, |h| if matches!(h.ended, Some((1, _))) { "game over" } else { "title" }, false);
    }
    next.call(exec, args)
}

/// A load replaces the whole block next.
fn jump_to_loaded(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    put_back(exec, |_| "load", false);
    next.call(exec, args)
}

/// A developer save was copied over the live block: that one is the player's own now. This runs at the frame's boundary,
/// before any game code of the update, and so does [`observe`], which clears the shared battle's gains.
pub(crate) fn replaced() {
    let ended = held().take();
    if let Some(h) = ended {
        *left_gains() = Some(h.battled());
        guard().borrowed = false;
        ffx_host::log::note("ffx save-borrow: ended by a developer save");
        events().push(json!({
            "kind": "restored", "exit": "devsave", "differs": 0, "room_changed": true, "spoils": {}, "errors": [],
        }));
    }
}

/// The game's thread is gone: the player's own block goes back into its memory, and nothing is borrowed any more.
pub(crate) fn stopped(arena: Option<&ffx_host::arena::Arena>) {
    if let Some(arena) = arena
        && let Some(h) = held().as_ref()
    {
        h.give_back(arena);
    }
    reset();
}

/// Every update, on the game's thread, and again before its draw: no autosave waits while the block is borrowed, and it
/// goes back when due.
pub(crate) fn observe(exec: &mut Exec) {
    if borrowed() && exec.mem().read::<u32>(NEED_AUTO_SAVE) != 0 {
        refuses(Writer::NeedAutoSave);
        exec.mem().write(NEED_AUTO_SAVE, 0u32);
    }
    serve_left_gains(exec);
    serve(exec);
}

/// Nothing is borrowed any more.
fn reset() {
    *held() = None;
    *left_gains() = None;
    *guard() = Guard::CLEAR;
    events().clear();
}

/// Self-checks only: the guard as a borrow sets it, until the game stops.
pub(crate) fn hold_for_self_check() {
    guard().borrow();
}

/// Self-checks only: calls each of the game's own writers once, as the game does, with a pack of the live block
/// in its buffers. The save machine's words are put back. What each returned, for the request results.
pub(crate) fn call_writers_for_self_check(exec: &mut Exec) -> Result<String, String> {
    /// `[0x00ce81f0]` the autosave's buffer; the save machine's buffer, size, timer and "list is full".
    const AUTOSAVE_BUFFER: u32 = 0x00ce_81f0;
    const MACHINE_BUFFER: u32 = 0x00ce_7308;
    const MACHINE_SIZE: u32 = 0x00ce_7304;
    const MACHINE_TIMER: u32 = 0x00ce_72e4;
    /// `TkMenuPreSave()`: packs the live block into `g_SaveFileBuffer`.
    const PRE_SAVE: u32 = 0x008b_50b0;
    const SIZE: u32 = 0x6900;
    let call = |exec: &mut Exec, name: &str, target: u32, args: &[u32]| {
        exec.call_cdecl(target, args).map_err(|e| format!("{name}: {e}"))
    };
    call(exec, "TkMenuPreSave", PRE_SAVE, &[])?;
    call(exec, "SaveDataPreDebugSave", PRE_DEBUG_SAVE, &[SAVE_FILE_BUFFER])?;
    let auto = call(exec, "AutoSave_DebugSave", AUTO_SAVE, &[0])?;
    let buffer = exec.mem().read::<u32>(AUTOSAVE_BUFFER);
    let file = call(exec, "autosave file", AUTOSAVE_WRITER, &[SIZE, buffer])?;
    let debug = call(exec, "debugSave", DEBUG_SAVE, &[1, SAVE_FILE_BUFFER, SIZE])?;
    let words = [SAVE_MACHINE_STATE, MACHINE_BUFFER, MACHINE_SIZE, MACHINE_TIMER];
    let before = words.map(|a| exec.mem().read::<u32>(a));
    for (a, v) in words.into_iter().zip([4, SAVE_FILE_BUFFER, SIZE, 0]) {
        exec.mem().write(a, v);
    }
    let menu = call(exec, "save menu slot", MENU_WRITER, &[0]);
    let state = exec.mem().read::<u32>(SAVE_MACHINE_STATE);
    for (a, v) in words.into_iter().zip(before) {
        exec.mem().write(a, v);
    }
    menu?;
    Ok(format!(
        "save writers: auto {} file {} debug {} menu state {state}",
        auto.cast_signed(),
        file.cast_signed(),
        debug.cast_signed()
    ))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_borrowed_block_refuses_every_writer_and_a_clear_guard_none() {
        let mut g = Guard::CLEAR;
        for w in Writer::ALL {
            assert_eq!(g.refuse(w), (false, false), "{w:?}");
        }
        assert_eq!(g, Guard::CLEAR);
        g.borrow();
        for w in Writer::ALL {
            assert_eq!(g.refuse(w), (true, true), "{w:?}: the first refusal is logged");
            assert_eq!(g.refuse(w), (true, false), "{w:?}: once per battle");
        }
        g.borrow();
        assert_eq!(g.refuse(Writer::MenuSlot), (true, true), "a new battle");
    }

    #[test]
    fn a_pack_of_the_borrowed_block_is_never_written_later() {
        let mut g = Guard::CLEAR;
        g.borrow();
        g.packed(false);
        g.borrowed = false;
        assert!(g.refuse(Writer::AutoSave).0);
        assert!(g.refuse(Writer::AutosaveFile).0);
        assert!(g.refuse(Writer::MenuSlot).0);
        assert!(!g.refuse(Writer::Pack).0, "FFXU packs the live block, which is the player's again");
        assert!(!g.refuse(Writer::Boosters).0 && !g.refuse(Writer::GameEdit).0, "nor does an edit read that pack");
        g.packed(false);
        assert!(g.refuse(Writer::AutoSave).0, "a pack somewhere else leaves the buffer as it is");
        g.packed(true);
        for w in Writer::ALL {
            assert!(!g.refuse(w).0, "{w:?}: the game packed the player's own block");
        }
    }

    /// A block with nothing in it but what the closure writes.
    fn block(f: impl FnOnce(&mut [u8])) -> Vec<u8> {
        let mut b = vec![0u8; SIZE];
        f(&mut b);
        b
    }

    fn put_item(b: &mut [u8], slot: usize, id: u16, count: u8) {
        b[ITEM_IDS + 2 * slot..ITEM_IDS + 2 * slot + 2].copy_from_slice(&id.to_le_bytes());
        b[ITEM_COUNTS + slot] = count;
    }

    #[test]
    fn a_borrow_keeps_the_players_config_and_names_and_takes_the_hosts_grid_kind() {
        let own = vec![0x11u8; SIZE];
        let mut host = vec![0xeeu8; SIZE];
        host[CONFIG..CONFIG + 4].copy_from_slice(&0xeeee_4eeeu32.to_le_bytes());
        let out = merge(&own, &host, KEEP_CONFIG | KEEP_NAMES);
        assert_eq!(u32_at(&out, CONFIG), 0x1111_5111, "all the player's own but bits 14-15");
        for (i, (&o, &h)) in out.iter().zip(&host).enumerate() {
            if NAMES.contains(&i) {
                assert_eq!(o, 0x11, "{i:#x}");
            } else if !(CONFIG..CONFIG + 4).contains(&i) {
                assert_eq!(o, h, "{i:#x}");
            }
        }
        assert_eq!(merge(&own, &host, 0), host);
    }

    #[test]
    fn the_own_block_goes_back_whole_unless_the_room_changed() {
        let own = vec![1u8; SIZE];
        let live = vec![2u8; SIZE];
        assert_eq!(own_block(&own, &live, false), own);
        let moved = own_block(&own, &live, true);
        let changed: Vec<usize> = (0..SIZE).filter(|&i| moved[i] != own[i]).collect();
        let place: Vec<usize> = (0..0x10).chain(0xa8..0xac).chain(0xb8..0xbc).chain(0xc0..0xd0).collect();
        assert_eq!(changed, place, "the place only");
    }

    /// A first borrow never stored the guest's place. A room change must not copy the host's event record.
    #[test]
    fn a_first_borrow_that_changes_room_keeps_the_hosts_story_out() {
        let mut own = vec![0x11u8; SIZE];
        own[0..2].copy_from_slice(&70u16.to_le_bytes());
        own[0x0c] = 3;
        let mut host = vec![0xeeu8; SIZE];
        host[0..2].copy_from_slice(&5u16.to_le_bytes());
        host[0x0c] = 9;
        host[0xbec..0xbee].copy_from_slice(&1545u16.to_le_bytes());
        let h = Held::new(own.clone(), host.clone(), 70);
        assert!(h.here.is_none());
        let back = restored(&h.own, h.here.as_ref(), &host, 67, true);
        assert_eq!(u16::from_le_bytes([back[0], back[1]]), 67, "the room the player stands in");
        assert_eq!(back[0x0c], 3, "not the host's entrance");
        assert_eq!(&back[0x04..0x10], &own[0x04..0x10]);
        assert_eq!(&back[0xc0..0xd0], &own[0xc0..0xd0]);
        assert_eq!(&back[0xbec..0xbee], &own[0xbec..0xbee], "not the host's story");
        // a second borrow's snapshot is still the place the guest's game wrote
        let here = (67u32, host.clone());
        let snapped = restored(&own, Some(&here), &vec![0x22; SIZE], 67, true);
        assert_eq!(&snapped[0..0x10], &host[0..0x10]);
    }

    #[test]
    fn a_win_brings_what_the_block_gained_and_only_the_commanded_ones_ap() {
        let start = block(|b| {
            b[GIL..GIL + 4].copy_from_slice(&1000u32.to_le_bytes());
            put_item(b, 0, 0x2000, 10);
            put_item(b, 1, 0x2001, 5);
        });
        let live = block(|b| {
            b[GIL..GIL + 4].copy_from_slice(&1750u32.to_le_bytes());
            put_item(b, 0, 0x2000, 8);
            put_item(b, 1, 0x2001, 7);
            put_item(b, 2, 0x2030, 1);
        });
        let (mut ap, mut unpaid) = ([0; ACTORS], [0; ACTORS]);
        (ap[0], ap[1], ap[2], ap[8]) = (45, 50, 9, 60);
        (unpaid[0], unpaid[2]) = (5, 9);
        let s = measure(&start, &live, &unpaid, &ap, 0b1_0000_0101);
        assert_eq!((s.gil, s.items.clone()), (750, vec![(0x2001, 2), (0x2030, 1)]));
        assert_eq!((s.ap[0], s.ap[1], s.ap[8]), (40, 0, 0), "the gain, not commanded, an aeon");
        assert_eq!(s.ap[2], 0, "only an older battle's");
        assert_eq!(s.check(), Ok(()));
        assert_eq!(measure(&start, &live, &unpaid, &ap, 0), Spoils::default(), "commanded nobody");
        assert_eq!(measure(&live, &start, &unpaid, &ap, 1).gil, 0, "a loss is not taken home");
    }

    #[test]
    fn spoils_from_outside_are_checked() {
        let ok = Spoils { gil: GIL_MAX, items: vec![(0x2000, 99), (0x206f, 1)], ap: [0; ACTORS] };
        assert_eq!(ok.check(), Ok(()));
        for items in [vec![(0x1fff, 1)], vec![(0x2070, 1)], vec![(0x2000, 0)], vec![(0x2000, 100)], vec![(0x2000, 1); 113]] {
            assert!(Spoils { items, ..Spoils::default() }.check().is_err());
        }
        assert!(Spoils { gil: GIL_MAX + 1, ..Spoils::default() }.check().is_err());
        let mut ap = [0; ACTORS];
        ap[7] = 1;
        assert!(Spoils { ap, ..Spoils::default() }.check().is_err(), "Seymour");
        ap = [0; ACTORS];
        ap[6] = crate::cheats::MAX_AMOUNT + 1;
        assert!(Spoils { ap, ..Spoils::default() }.check().is_err());
    }

    const FIGHT: Facts =
        Facts { battle: true, jump: false, results: false, screen: false, gains: true, roam: false, again: false };
    const PAYING: Facts = Facts { battle: false, results: true, ..FIGHT };
    const AFTER: Facts = Facts { battle: false, ..FIGHT };
    const FIELD: Facts = Facts { gains: false, roam: true, ..AFTER };

    fn held_block() -> Held {
        Held::new(vec![0; SIZE], vec![0; SIZE], 70)
    }

    #[test]
    fn the_own_block_is_back_before_the_copy_is_let_go() {
        let exec = crate::test_support::test_exec(Table::new());
        exec.mem().write_bytes(SAVE, &[2; SIZE]);
        let own = vec![1u8; SIZE];
        let mut seen = Vec::new();
        hand_over(&exec, &own, || seen = read_block(&exec));
        assert!(seen == own);
    }

    #[test]
    fn no_borrow_while_the_players_own_autosave_waits() {
        use crate::map_jump::{CURRENT_MAP, MENU_RESERVE};
        let exec = crate::test_support::test_exec(Table::new());
        exec.mem().write(CURRENT_MAP, 70u32);
        exec.mem().write(MENU_RESERVE, u32::MAX);
        assert_eq!(borrow_refusal(&exec), None);
        exec.mem().write(NEED_AUTO_SAVE, 1u32);
        assert_eq!(borrow_refusal(&exec), Some("Saving, try again in a moment."));
        assert_eq!(exec.mem().read::<u32>(NEED_AUTO_SAVE), 1, "the autosave still waits");
    }

    #[test]
    fn a_second_borrow_keeps_the_first_ones_facts() {
        let block = |n: u8| vec![n; SIZE];
        let mut h = Held::borrowed(None, block(1), 70, &block(2), 0);
        assert_eq!((&h.own, &h.start, h.room, h.commanded), (&block(1), &block(2), 70, 0));
        h.commanded = 0b101;
        h.unpaid[0] = 40;
        h.due(FIELD);
        // In room 67 now, whose place the game wrote into the host's block.
        let h = Held::borrowed(Some(h), block(3), 67, &block(4), 0);
        assert_eq!((&h.own, &h.start, h.room, h.commanded), (&block(1), &block(4), 70, 0b101));
        assert_eq!(h.unpaid[0], 40);
        assert_eq!((h.updates, h.roam), (0, 0), "the wait for a battle starts again");
        assert_eq!(h.place(67, &block(4)), block(3), "not the place of the host's new block");
        assert_eq!(h.place(68, &block(5)), block(5), "the game wrote the next room's place itself");
        // A third one in the same room: the live place is the second host's.
        let h = Held::borrowed(Some(h), block(4), 67, &block(6), 0);
        assert_eq!(h.place(67, &block(6)), block(3));
        // Back in the first room, the player's own block has the right place.
        assert!(Held::borrowed(Some(h), block(7), 70, &block(8), 0).here.is_none());
    }

    #[test]
    fn a_won_battle_gives_the_block_back_only_after_the_results() {
        let mut h = held_block();
        assert!(!h.due(FIELD), "borrowed, the battle is still to come");
        assert!(!h.due(FIGHT));
        h.ended = Some((2, [7; ACTORS]));
        assert!(!h.due(AFTER), "the results are still to come");
        assert!(!h.due(PAYING));
        assert!(!h.due(Facts { jump: true, ..AFTER }), "a room change is queued");
        assert!(h.due(AFTER));
        assert_eq!(h.exit(), "win");
    }

    #[test]
    fn results_that_never_come_do_not_hold_the_block() {
        let mut h = held_block();
        h.due(FIGHT);
        h.ended = Some((3, [0; ACTORS]));
        let roam = Facts { roam: true, ..AFTER };
        assert_eq!((1..).find(|_| h.due(roam)), Some(ROAM_UPDATES));
        assert_eq!(h.exit(), "flee");
        let mut h = held_block();
        h.due(FIGHT);
        h.ended = Some((2, [0; ACTORS]));
        assert_eq!((1..).find(|_| h.due(AFTER)), Some(RESULTS_UPDATES));
    }

    #[test]
    fn an_abort_in_battle_waits_for_its_end_and_brings_nothing() {
        let mut h = held_block();
        h.commanded = 0x7f;
        h.asked = Some(Asked::Abort);
        for _ in 0..5000 {
            assert!(!h.due(FIGHT));
        }
        h.ended = Some((2, [9; ACTORS]));
        assert!(!h.due(PAYING));
        assert!(h.due(FIELD));
        assert_eq!((h.exit(), h.spoils(&vec![0xff; SIZE])), ("abort", Spoils::default()));
        let mut h = held_block();
        h.asked = Some(Asked::Abort);
        assert!(h.due(AFTER), "no battle yet: at once, whatever an older battle left");
    }

    /// The sharing ends while the player reads the results: the win was won before.
    #[test]
    fn an_abort_after_the_battles_end_keeps_what_was_won() {
        let live = block(|b| b[GIL] = 50);
        let won = |before: Option<Asked>| {
            let mut h = held_block();
            h.commanded = 1;
            h.due(FIGHT);
            before.into_iter().for_each(|asked| h.ask(asked));
            h.ended = Some((2, [9; ACTORS]));
            h.due(PAYING);
            h
        };
        let mut h = won(None);
        h.ask(Asked::Abort);
        assert!(!h.due(PAYING), "the results still pay");
        assert!(h.due(AFTER));
        let s = h.spoils(&live);
        assert_eq!((h.exit(), s.gil, s.ap[0]), ("win", 50, 9));
        // who left the battle while it ran gets nothing for it, however often the block is asked for
        let mut h = won(Some(Asked::Abort));
        h.ask(Asked::Abort);
        assert!(h.due(AFTER));
        assert_eq!((h.exit(), h.spoils(&live)), ("abort", Spoils::default()));
        // spoils from outside count whenever they come, and an abort after them takes nothing back
        let other = Spoils { gil: 7, ..Spoils::default() };
        let mut h = won(None);
        h.ask(Asked::Restore(other.clone()));
        h.ask(Asked::Abort);
        assert_eq!((h.exit(), h.spoils(&live)), ("restore", other));
        // nothing was fought: at once, as ever
        let mut h = held_block();
        h.ask(Asked::Abort);
        assert!(h.due(AFTER));
        assert_eq!(h.exit(), "abort");
    }

    #[test]
    fn no_restore_under_an_open_screen() {
        let open = Facts { screen: true, gains: false, ..AFTER };
        let mut h = held_block();
        h.asked = Some(Asked::Abort);
        for _ in 0..5000 {
            assert!(!h.due(open), "before a battle");
        }
        assert!(h.due(FIELD), "closed");
        let mut h = held_block();
        h.due(FIGHT);
        h.ended = Some((2, [7; ACTORS]));
        for _ in 0..5000 {
            assert!(!h.due(open), "after a battle, whatever the longest wait");
        }
        assert!(h.due(FIELD));
    }

    /// Every bit of the menu mask, a menu asked for and the grid's own flag hold the block; the title does not.
    #[test]
    fn any_menu_bit_and_the_sphere_grid_are_a_screen() {
        use crate::map_jump::{CURRENT_MAP, MENU_ACTIVE_MASK, MENU_RESERVE, TITLE_MAP};
        let exec = crate::test_support::test_exec(Table::new());
        exec.mem().write(CURRENT_MAP, 70u32);
        exec.mem().write(MENU_RESERVE, u32::MAX);
        assert!(!screen(&exec));
        for bit in 0..32 {
            exec.mem().write(MENU_ACTIVE_MASK, 1u32 << bit);
            assert!(screen(&exec), "menu bit {bit}");
        }
        exec.mem().write(MENU_ACTIVE_MASK, 0u32);
        exec.mem().write(crate::save_editor::SPHERE_GRID_RUNNING, 1u32);
        assert!(screen(&exec), "the sphere grid");
        exec.mem().write(CURRENT_MAP, TITLE_MAP);
        assert!(!screen(&exec), "the title");
        exec.mem().write(CURRENT_MAP, 70u32);
        exec.mem().write(crate::save_editor::SPHERE_GRID_RUNNING, 0u32);
        exec.mem().write(MENU_RESERVE, 0u32);
        assert!(screen(&exec), "a menu asked for");
    }

    #[test]
    fn a_quit_puts_the_own_block_back_whole() {
        let exec = crate::test_support::test_exec(Table::new());
        exec.mem().write_bytes(SAVE, &vec![0xee; SIZE]);
        let own: Vec<u8> = (0..SIZE).map(|i| (i % 251).to_le_bytes()[0]).collect();
        Held::new(own.clone(), vec![0xee; SIZE], 70).give_back(exec.arena());
        assert_eq!(read_block(&exec), own);
        assert_eq!(exec.mem().read::<u8>(SAVE + 0x68c0), 0, "nothing past its end");
    }

    /// The gains in memory are the shared battle's only when one was fought: else they are the player's own, whose
    /// results are still to come.
    #[test]
    fn only_a_shared_battles_gains_are_cleared() {
        let mut h = held_block();
        h.due(FIELD);
        assert!(!h.battled(), "nothing was fought on the borrow");
        h.due(FIGHT);
        assert!(h.battled());
        let mut h = held_block();
        h.ended = Some((3, [0; ACTORS]));
        assert!(h.battled(), "over between two looks");
    }

    #[test]
    fn only_who_has_joined_is_paid() {
        for (flags, paid) in [(0x00, false), (0x01, false), (0x10, true), (0x11, true)] {
            let own = block(|b| b[PLY + PLY_SIZE * 6 + PLY_FLAGS] = flags);
            assert_eq!(joined(&own, 6), paid, "{flags:#x}");
            assert!(!joined(&own, 5), "{flags:#x}: another one's flags");
        }
    }

    /// In a process of its own: the hold and the guard are the whole library's.
    #[test]
    fn a_second_borrow_that_fails_says_the_block_is_back() {
        use crate::map_jump::{CURRENT_MAP, MENU_RESERVE};
        if !crate::test_support::alone("save_borrow::tests::a_second_borrow_that_fails_says_the_block_is_back") {
            return;
        }
        // No game code here, so the call that rebuilds the grid's totals fails.
        let mut exec = crate::test_support::test_exec(Table::new());
        exec.mem().write(MENU_RESERVE, u32::MAX);
        exec.mem().write(CURRENT_MAP, 67u32);
        exec.mem().write_bytes(SAVE, &[3; SIZE]);
        *held() = Some(Held::new(vec![1; SIZE], vec![2; SIZE], 70));
        guard().borrow();
        let said = borrow(&mut exec, &[4; SIZE], 0);
        assert!(said.as_ref().is_err_and(|e| e.starts_with("save borrow failed: ")), "{said:?}");
        assert!(!borrowed());
        assert!(held().is_none());
        let told = take_events(|e| (true, e.to_owned())).unwrap_or_default();
        let told: serde_json::Value = serde_json::from_str(&told).unwrap_or_default();
        assert_eq!(told.as_array().map(Vec::len), Some(2), "{told}");
        assert_eq!((&told[0]["kind"], &told[0]["exit"]), (&"restored".into(), &"failed".into()), "{told}");
        assert_eq!(told[1]["kind"], "not_borrowed", "the answer to the borrow that was asked for: {told}");
        let live = read_block(&exec);
        assert_eq!((live[0], live[GIL]), (3, 1), "the player's own, in the room the player is in");
        // A first borrow that fails was never told as borrowed: only its answer comes.
        exec.mem().write(CURRENT_MAP, 70u32);
        assert!(borrow(&mut exec, &[4; SIZE], 0).is_err());
        assert!(!borrowed());
        let told = take_events(|e| (true, e.to_owned())).unwrap_or_default();
        assert!(told.contains("not_borrowed") && !told.contains("restored"), "{told}");
        assert_eq!(read_block(&exec), live);
    }

    /// In a process of its own, as the hold is the whole library's: a guest has won and reads its results, the next
    /// battle's borrow is refused, and the sharing ends. The boundary jobs themselves, on a game of stand-ins.
    #[test]
    fn a_win_is_paid_whatever_is_asked_under_its_results() {
        use crate::map_jump::{CURRENT_MAP, MENU_ACTIVE_MASK, MENU_RESERVE};
        use ffx_host::table::{Entry, Port};
        if !crate::test_support::alone("save_borrow::tests::a_win_is_paid_whatever_is_asked_under_its_results") {
            return;
        }
        const TIDUS_AP: u32 = SAVE + 0x55cc + 0x14;
        let mut table = Table::new();
        for (addr, port) in [
            (crate::devboot::EI_ABM_PARA_GET, (|_, _| Ret::eax(0)) as fn(&mut Exec, &Args) -> Ret),
            (SET_ITEM_WINDOW, |_, _| Ret::eax(0)),
            (crate::cheats::MS_SAVE_ADD_AP, |e, args| {
                let at = SAVE + 0x55cc + 0x94 * args.arg(Conv::Cdecl, 0) + 0x14;
                let had: u32 = e.mem().read(at);
                e.mem().write(at, had + args.arg(Conv::Cdecl, 1));
                Ret::eax(0)
            }),
            (crate::cheats::MS_SAVE_ITEM_USE, |e, args| {
                e.mem().write(SAVE + 0x3ecc, args.arg(Conv::Cdecl, 0) as u16);
                e.mem().write(SAVE + 0x40cc, args.arg(Conv::Cdecl, 1) as u8);
                Ret::eax(0)
            }),
        ] {
            table.register(addr, Entry { name: "test", conv: Conv::Cdecl, words: 2, port: Port::Exec(port) });
        }
        let end = Entry { name: "test", conv: Conv::Cdecl, words: 4, port: Port::Exec(|_, _| Ret::eax(0)) };
        table.register(BATTLE_END, end);
        assert!(table.chain(BATTLE_END, Link::Rust(battle_end)));
        let mut exec = crate::test_support::test_exec(table);
        // an empty table: no level has a price
        ffx_battle::menu::bridge::PLY_ROM.set(&mut exec.mem(), 0x0250_0000);
        exec.mem().write(MENU_RESERVE, u32::MAX);
        exec.mem().write(CURRENT_MAP, 70u32);
        let own = block(|b| {
            b[GIL] = 100;
            b[PLY + PLY_FLAGS] = PLY_JOINED;
        });
        let host = block(|b| b[GIL] = 7);
        for (what, next, abort) in [
            ("the results alone", false, false),
            ("the sharing ends", false, true),
            ("the next battle's start", true, true),
        ] {
            exec.mem().write_bytes(SAVE, &own);
            assert_eq!(borrow(&mut exec, &host, 0).map(|_| ()), Ok(()), "{what}");
            commanded(1).unwrap();
            exec.mem().write(crate::map_jump::BATTLE, 1u8);
            observe(&mut exec);
            // its end, and its results: 9 AP, 50 gil and two of an item
            exec.mem().write(COUNTS, 1u8);
            exec.mem().write(AP, 9u32);
            exec.call_cdecl(BATTLE_END, &[0, 0, 0, 2]).unwrap();
            exec.mem().write(crate::map_jump::BATTLE, 0u8);
            exec.mem().write(MENU_ACTIVE_MASK, RESULTS);
            exec.mem().write(SAVE + 0x3d48, 57u32);
            exec.mem().write(SAVE + 0x3ecc, 0x2001u16);
            exec.mem().write(SAVE + 0x40cc, 2u8);
            observe(&mut exec);
            if next {
                let said = borrow(&mut exec, &host, 0);
                assert_eq!(said.unwrap_err(), "save borrow refused: the last shared battle is not over yet");
            }
            if abort {
                let said = super::abort(&mut exec);
                assert_eq!(said.as_deref(), Ok("save abort: waits for the game to let go of the block"), "{what}");
            }
            observe(&mut exec);
            assert!(borrowed(), "{what}: the results still pay");
            exec.mem().write(MENU_ACTIVE_MASK, 0u32);
            observe(&mut exec);
            assert!(!borrowed(), "{what}");
            let told = take_events(|e| (true, e.to_owned())).unwrap_or_default();
            let told: serde_json::Value = serde_json::from_str(&told).unwrap_or_default();
            let back = told.as_array().and_then(|all| all.last()).unwrap();
            assert_eq!((&back["kind"], &back["exit"]), (&"restored".into(), &"win".into()), "{what}: {told}");
            assert_eq!(back["differs"], json!(0), "{what}");
            assert_eq!(back["spoils"], json!({"gil": 50, "items": [[0x2001, 2]], "ap": [[0, 9]]}), "{what}");
            assert_eq!(back["errors"], json!([]), "{what}");
            let mem = exec.mem();
            assert_eq!((mem.read::<u32>(SAVE + 0x3d48), mem.read::<u32>(TIDUS_AP)), (150, 9), "{what}");
        }
    }

    /// In a process of its own, as the hold is the whole library's. A developer save has nothing of the game to call.
    #[test]
    fn a_developer_save_leaves_no_gains_of_a_shared_battle() {
        use crate::map_jump::{BATTLE, MENU_ACTIVE_MASK, MENU_RESERVE};
        if !crate::test_support::alone("save_borrow::tests::a_developer_save_leaves_no_gains_of_a_shared_battle") {
            return;
        }
        const GIL_WON: u32 = 0x0231_0f6c;
        let mut exec = crate::test_support::test_exec(Table::new());
        exec.mem().write(MENU_RESERVE, u32::MAX);
        let mut left = |fought: bool, battle: u8| {
            let mut h = held_block();
            h.fought = fought;
            *held() = Some(h);
            guard().borrow();
            exec.mem().write(BATTLE, battle);
            exec.mem().write(GIL_WON, 7u32);
            replaced();
            assert!(!borrowed());
            observe(&mut exec);
            let first = exec.mem().read::<u32>(GIL_WON);
            // Earned after the save; then the next update.
            exec.mem().write(GIL_WON, 9u32);
            exec.mem().write(BATTLE, 0u8);
            observe(&mut exec);
            let then = exec.mem().read::<u32>(GIL_WON);
            exec.mem().write(GIL_WON, 11u32);
            observe(&mut exec);
            (first, then, exec.mem().read::<u32>(GIL_WON))
        };
        assert_eq!(left(false, 0), (7, 9, 11), "no shared battle: the player's own gains stay");
        assert_eq!(left(true, 0), (0, 9, 11), "cleared once, the next battle is the player's own");
        assert_eq!(left(true, 1), (0, 0, 11), "the shared battle went on: cleared at its end too");
        assert_eq!(left(false, 1), (0, 0, 11), "it began since the last look");
        // A results screen that is up has counts of its own.
        exec.mem().write(MENU_ACTIVE_MASK, RESULTS);
        for (state, after) in [(0x18u32, 0x18u32), (0x1c, 0x2a), (0x20, 0x2a), (0x29, 0x2a), (0x2b, 0x2b), (6, 6)] {
            exec.mem().write(RESULTS_STATE, state);
            exec.mem().write(RESULTS_GIL_LEFT, 5u32);
            exec.mem().write(RESULTS_GEAR_LEFT, 1u32);
            clear_gains(&exec);
            let mem = exec.mem();
            assert_eq!((mem.read::<u32>(RESULTS_GIL_LEFT), mem.read::<u32>(RESULTS_GEAR_LEFT)), (0, 0));
            assert_eq!(mem.read::<u32>(RESULTS_STATE), after, "{state:#x}");
        }
    }

    #[test]
    fn a_win_without_results_brings_no_ap() {
        let live = block(|b| b[GIL] = 50);
        for (facts, ap) in [(AFTER, 0), (PAYING, 9)] {
            let mut h = held_block();
            h.commanded = 1;
            h.due(FIGHT);
            h.ended = Some((2, [9; ACTORS]));
            h.due(facts);
            let s = h.spoils(&live);
            assert_eq!((s.gil, s.ap[0]), (50, ap), "{facts:?}");
        }
    }

    #[test]
    fn a_borrow_nobody_uses_ends_by_itself() {
        let mut h = held_block();
        assert_eq!((1..).find(|_| h.due(FIELD)), Some(NO_BATTLE_UPDATES));
        assert_eq!(h.exit(), "no battle");
    }

    /// The waits are as long as they say with two looks an update.
    #[test]
    fn a_second_look_in_an_update_does_not_shorten_a_wait() {
        let waited = |h: &mut Held, facts: Facts| {
            (1u32..).find(|&update| {
                (0..2).any(|_| {
                    let again = h.again(update);
                    h.due(Facts { again, ..facts })
                })
            })
        };
        assert_eq!(waited(&mut held_block(), FIELD), Some(NO_BATTLE_UPDATES));
        for (facts, updates) in [(Facts { roam: true, ..AFTER }, ROAM_UPDATES), (AFTER, RESULTS_UPDATES)] {
            let mut h = held_block();
            h.due(FIGHT);
            h.ended = Some((2, [0; ACTORS]));
            assert_eq!(waited(&mut h, facts), Some(updates), "{facts:?}");
        }
    }

    /// `TrophyGetError` runs in the update and again in its draw, so [`observe`] looks more than once an update. In a
    /// process of its own, as the hold is the whole library's. The clock of this executor stands still: one update.
    #[test]
    fn looks_in_one_update_are_one_update_of_the_wait() {
        use crate::map_jump::MENU_RESERVE;
        if !crate::test_support::alone("save_borrow::tests::looks_in_one_update_are_one_update_of_the_wait") {
            return;
        }
        let mut exec = crate::test_support::test_exec(Table::new());
        exec.mem().write(MENU_RESERVE, u32::MAX);
        exec.mem().write(COUNTS, [1u8; 8]);
        let mut h = held_block();
        h.fought = true;
        h.ended = Some((2, [0; ACTORS]));
        *held() = Some(h);
        guard().borrow();
        for look in 1..=2 * RESULTS_UPDATES {
            observe(&mut exec);
            assert!(borrowed(), "given back at look {look} of one update");
        }
        assert_eq!(held().as_ref().map(|h| h.updates), Some(1));
    }

    #[test]
    fn a_lost_battle_and_a_flee_bring_nothing() {
        for (how, exit) in [(1, "lost"), (3, "flee"), (5, "flee"), (6, "reset")] {
            let mut h = held_block();
            h.commanded = 0x7f;
            h.ended = Some((how, [9; ACTORS]));
            assert_eq!((h.exit(), h.spoils(&vec![0xff; SIZE])), (exit, Spoils::default()));
        }
    }
}
