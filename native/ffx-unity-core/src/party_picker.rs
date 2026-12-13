// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B150, party-picker).

//! Read-only reader for the game's character selects in the Triangle menu.
//!
//! The game picks a party member in three places, all over the same list, `g_TkMenuPlayers` (`0x01841c14`, the
//! menu's u8 character ids in row order):
//!
//! - **The main menu's member select** (`TkMenuCtrlMain` `0x008e0350` states 6/7 on `g_TkMenuMainRecord + 0x1c`):
//!   after Abilities, Equipment, Status, Overdrive or the Sphere Grid is confirmed in the option list. The cursor is
//!   `g_TkMenuCurrentPlayerPos` (`0x01841c28`); up/down (`TkMenuSetPrev/NextPlayer2`) wrap it over
//!   `g_TkMenuPlayerListMax2` (`0x01841c20`, every row drawn), and confirm is refused (sound `0x80000003`) on a row
//!   at or past `TkMenuGetPlayerListMax()` (`0x01841c1c`, or the second count while the ignore-join flag
//!   `0x01840870` is set): those rows are drawn greyed. The option being opened is
//!   `g_TkMenuMainOptions[g_TkMenuMainOptionCursor]` (`0x01871568`, 8 bytes each; `0x01871548`).
//! - **The target window** of Items › use and Abilities › cast (`MenuItem_OpenTargetWindow` `0x008c9240`, kept in
//!   `0x0186a39c`, control `MenuItem_TargetWindowCtrl_008c7430`): its cursor is `i16 +0x48`, input is taken in its
//!   state 5 (`+0x28`), over `TkMenuGetPlayerListMax()` rows (party, `+0x58` 0) or the aeons (`+0x58` 1). A
//!   one-target command (`u8 0x0186a391` 1) may confirm only a row whose bit is set in `u16 0x0186a3a4` (the rows
//!   the game draws in colour; the others are grey); an all-target command (0) has no cursor.
//! - **Inside a member page** (Abilities, Equipment, Status, Overdrive): L1/R1 (pad bits 4/8, held alone) step
//!   `g_TkMenuCurrentPlayerPos` over `TkMenuGetPlayerListMax()` (`TkMenuSetPrev/NextPlayer`).
//!
//! Each member's model id is `PLAYER_MODELS[character]` (`0x00c423a0`, `MsGetChrID`'s table). Runs as an
//! update-boundary observer on the game's main thread: one mask read while no menu is open, and allocation-free.
//! Never writes to guest memory.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::save::bridge::ms_get_save_weapon;
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

use crate::battle::{Overlay, Source};

/// `g_TkMenuMainActiveMask`.
const MENU_MAIN_MASK: u32 = 0x0184_08ec;
/// The main menu (`0x2`) and the member pages: Abilities `0x4`, Items `0x8`, Equipment `0x10`, Status `0x40`,
/// Overdrive `0x20_0000`.
const MAIN_MENU_BIT: u32 = 0x2;
const PAGE_BITS: u32 = 0x4 | 0x10 | 0x40 | 0x20_0000;
const ITEMS_BIT: u32 = 0x8;
const WATCHED_BITS: u32 = MAIN_MENU_BIT | PAGE_BITS | ITEMS_BIT;
/// `g_TkMenuSlots` slot 1: `g_TkMenuMainRecord`.
const MENU_SLOT_MAIN: u32 = 0x0184_0888 + 4;
const MENU_PLAYERS: u32 = 0x0184_1c14;
const MENU_PLAYER_LIST_MAX: u32 = 0x0184_1c1c;
const MENU_PLAYER_LIST_MAX2: u32 = 0x0184_1c20;
const MENU_PLAYER_PARTY_MASK: u32 = 0x0184_1c24;
const MENU_CURRENT_PLAYER_POS: u32 = 0x0184_1c28;
const MENU_MAIN_IGNORE_JOIN: u32 = 0x0184_0870;
const MENU_MAIN_OPTION_CURSOR: u32 = 0x0187_1548;
const MENU_MAIN_OPTIONS: u32 = 0x0187_1568;
const MENU_MAIN_MAX_OPTIONS: u32 = 0x0187_1688;
/// `0x0186a39c`: the item/ability target window (`ITEM_WINDOW2`).
const TARGET_WINDOW: u32 = 0x0186_a39c;
/// `g_TkMenuWindows`: 32 records of `0x98` bytes; a record is in use while `+0x40` is set.
const MENU_WINDOWS: u32 = 0x0184_0900;
const MENU_WINDOW_SIZE: u32 = 0x98;
const MENU_WINDOW_COUNT: u32 = 32;
/// The target window's control handler at `+0xc`.
const TARGET_WINDOW_CTRL: u32 = 0x008c_7430;
const ABILITY_SINGLE: u32 = 0x0186_a391;
const TARGET_MASK: u32 = 0x0186_a3a4;
/// `MsGetChrID`'s model table (u32 per character).
const PLAYER_MODELS: u32 = 0x00c4_23a0;
/// `g_SaveData`'s `ply_save` array (stride `0x94`, flags at `+0x2c`, weapon slot `+0x2d`, armour slot `+0x2e`).
const PLY_SAVE: u32 = 0x0113_205c;
const PLY_SAVE_SIZE: u32 = 0x94;
const PLY_SAVE_FLAGS_OFF: u32 = 0x2c;
const PLY_SAVE_WEAPON_OFF: u32 = 0x2d;
const PLY_SAVE_ARMOUR_OFF: u32 = 0x2e;
const MAX_PLY_SAVE: u8 = 18;

/// `TkMenuCtrlMain` member-select states (6 enters, 7 takes input).
const CTRL_SELECT_ENTER: u32 = 6;
const CTRL_SELECT: u32 = 7;
/// The target window's input state.
const TARGET_INPUT: u32 = 5;

/// Wire format (`native/include/ffx_unity_party_picker.h`).
pub const MAGIC: [u8; 4] = *b"FXPP";
pub const VERSION: u16 = 2;
pub const BYTES: usize = 96;
pub const MAX_ROWS: usize = 8;

/// What the game is asking for.
pub const MODE_NONE: u8 = 0;
/// The main menu's member select (states 6/7).
pub const MODE_SELECT: u8 = 1;
/// The Items/Abilities target window over the party.
pub const MODE_TARGET: u8 = 2;
/// A member page is open (Abilities, Equipment, Status, Overdrive): the member it shows, L1/R1 switch.
pub const MODE_PAGE: u8 = 3;

/// Header flags.
pub const FLAG_INPUT_READY: u8 = 0x01;
/// The target window's command is for one target (it has a cursor).
pub const FLAG_SINGLE: u8 = 0x02;
/// The target window lists aeons, not the party.
pub const FLAG_AEONS: u8 = 0x04;

/// One update's character-select state (fixed size, no allocation).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct PickerState {
    pub update: u32,
    pub mode: u8,
    pub flags: u8,
    /// Rows drawn (`ListMax2` in the member select; the selectable count in the target window and pages).
    pub rows: u8,
    /// Rows that can be chosen, from the top (`TkMenuGetPlayerListMax()`).
    pub selectable: u8,
    pub party_mask: u8,
    /// The game's cursor row (-1 none).
    pub cursor: i8,
    /// The main menu option being opened (its menu id, low 16 bits).
    pub option: u16,
    pub ctrl_state: u32,
    /// The target window's coloured rows (bit per row).
    pub target_mask: u16,
    pub players: [u8; MAX_ROWS],
    pub member_flags: [u8; MAX_ROWS],
    pub models: [u16; MAX_ROWS],
    /// Equipped weapon 3D model id (`0x4000 | n`, 0 = none), as `MsGetSaveChrWeaponModel`.
    pub weapon_models: [u16; MAX_ROWS],
    /// Equipped armour 3D model id (`0x4000 | n`, 0 = none), as `MsGetSaveChrArmorModel`.
    pub armour_models: [u16; MAX_ROWS],
}

impl Default for PickerState {
    fn default() -> Self {
        Self {
            update: 0,
            mode: MODE_NONE,
            flags: 0,
            rows: 0,
            selectable: 0,
            party_mask: 0,
            cursor: -1,
            option: 0,
            ctrl_state: 0,
            target_mask: 0,
            players: [0xff; MAX_ROWS],
            member_flags: [0; MAX_ROWS],
            models: [0; MAX_ROWS],
            weapon_models: [0; MAX_ROWS],
            armour_models: [0; MAX_ROWS],
        }
    }
}

fn count<S: Source>(mem: &Overlay<'_, S>, at: u32) -> u8 {
    mem.read::<i32>(at).clamp(0, MAX_ROWS as i32) as u8
}

/// `TkMenuGetPlayerListMax()`: the second count while the ignore-join flag is set.
fn list_max<S: Source>(mem: &Overlay<'_, S>) -> u8 {
    if mem.read::<u32>(MENU_MAIN_IGNORE_JOIN) != 0 {
        count(mem, MENU_PLAYER_LIST_MAX2)
    } else {
        count(mem, MENU_PLAYER_LIST_MAX)
    }
}

/// The target window when it is open and is the item/ability target window: its address.
fn target_window<S: Source>(mem: &Overlay<'_, S>) -> Option<u32> {
    let w = mem.read::<u32>(TARGET_WINDOW);
    let end = MENU_WINDOWS + MENU_WINDOW_SIZE * MENU_WINDOW_COUNT;
    if w < MENU_WINDOWS || w >= end || !(w - MENU_WINDOWS).is_multiple_of(MENU_WINDOW_SIZE) {
        return None;
    }
    if mem.read::<u8>(w + 0x40) == 0 || mem.read::<u32>(w + 0xc) != TARGET_WINDOW_CTRL {
        return None;
    }
    Some(w)
}

fn main_ctrl_state<S: Source>(mem: &Overlay<'_, S>) -> Option<u32> {
    let rec = mem.read::<u32>(MENU_SLOT_MAIN);
    (rec != 0).then(|| mem.read::<u32>(rec.wrapping_add(0x1c)))
}

/// The 3D model id (`0x4000 | n`, 0 none) of the equipment record worn in `slot` (`ply_save` `+0x2d`/`+0x2e`), read
/// through `MsGetSaveWeapon`: 0 for an empty slot (0xff) or a free record.
fn read_gear_model<M: Mem>(mem: &mut M, slot: u8) -> u16 {
    if slot == 0xff {
        return 0;
    }
    let ptr = ms_get_save_weapon(mem, u32::from(slot), 0);
    if ptr == 0 || mem.read::<u8>(ptr.wrapping_add(2)) == 0 {
        return 0;
    }
    mem.read::<u16>(ptr.wrapping_add(0xc))
}

/// The equipped weapon and armour model ids (`0x4000 | n`, 0 none) of character `chr` (`ply_save[chr]`), as the
/// party picker shows them (lane B150) and the battle's reserve portraits draw them (lane B284). Read-only.
pub(crate) fn equipped_gear_models<M: Mem>(mem: &mut M, chr: u8) -> (u16, u16) {
    if chr >= MAX_PLY_SAVE {
        return (0, 0);
    }
    let base = PLY_SAVE + u32::from(chr) * PLY_SAVE_SIZE;
    let w_slot = mem.read::<u8>(base + PLY_SAVE_WEAPON_OFF);
    let a_slot = mem.read::<u8>(base + PLY_SAVE_ARMOUR_OFF);
    (read_gear_model(mem, w_slot), read_gear_model(mem, a_slot))
}

fn fill_rows<S: Source>(mem: &mut Overlay<'_, S>, s: &mut PickerState, rows: u8) {
    s.rows = rows;
    for i in 0..usize::from(rows) {
        let chr = mem.read::<u8>(MENU_PLAYERS + i as u32);
        s.players[i] = chr;
        if chr < MAX_PLY_SAVE {
            let base = PLY_SAVE + u32::from(chr) * PLY_SAVE_SIZE;
            s.member_flags[i] = mem.read::<u8>(base + PLY_SAVE_FLAGS_OFF);
            s.models[i] = mem.read::<u32>(PLAYER_MODELS + 4 * u32::from(chr)) as u16;
            (s.weapon_models[i], s.armour_models[i]) = equipped_gear_models(mem, chr);
        }
    }
}

/// Reads the character-select state from guest memory (read-only).
#[must_use]
pub fn read<S: Source>(source: &S, update: u32) -> PickerState {
    let mut mem = Overlay::new(source);
    let mut s = PickerState { update, ..PickerState::default() };
    let mask = mem.read::<u32>(MENU_MAIN_MASK);
    if mask & WATCHED_BITS == 0 {
        return s;
    }
    s.party_mask = mem.read::<i32>(MENU_PLAYER_PARTY_MASK).clamp(0, 3) as u8;
    let selectable = list_max(&mem);

    // the target window sits over the Items/Abilities page: it wins
    if mask & (ITEMS_BIT | 0x4) != 0
        && let Some(w) = target_window(&mem)
    {
        s.mode = MODE_TARGET;
        s.ctrl_state = mem.read::<u32>(w + 0x28);
        if mem.read::<u32>(w + 0x58) != 0 {
            s.flags |= FLAG_AEONS;
        }
        let single = mem.read::<u8>(ABILITY_SINGLE) == 1;
        if single {
            s.flags |= FLAG_SINGLE;
        }
        if s.ctrl_state == TARGET_INPUT {
            s.flags |= FLAG_INPUT_READY;
        }
        s.target_mask = mem.read::<u16>(TARGET_MASK);
        s.selectable = selectable;
        let cursor = i32::from(mem.read::<i16>(w + 0x48));
        s.cursor = if single && (0..i32::from(selectable)).contains(&cursor) { cursor as i8 } else { -1 };
        if s.flags & FLAG_AEONS == 0 {
            fill_rows(&mut mem, &mut s, selectable);
        }
        return s;
    }

    if mask & MAIN_MENU_BIT != 0
        && let Some(state) = main_ctrl_state(&mem)
        && (state == CTRL_SELECT_ENTER || state == CTRL_SELECT)
    {
        s.mode = MODE_SELECT;
        s.ctrl_state = state;
        if state == CTRL_SELECT {
            s.flags |= FLAG_INPUT_READY;
        }
        let rows = count(&mem, MENU_PLAYER_LIST_MAX2);
        s.selectable = selectable.min(rows);
        let pos = mem.read::<i32>(MENU_CURRENT_PLAYER_POS);
        s.cursor = if (0..i32::from(rows)).contains(&pos) { pos as i8 } else { -1 };
        let options = mem.read::<i32>(MENU_MAIN_MAX_OPTIONS).clamp(0, 36);
        let option = mem.read::<i32>(MENU_MAIN_OPTION_CURSOR);
        if (0..options).contains(&option) {
            s.option = mem.read::<u32>(MENU_MAIN_OPTIONS + 8 * option as u32) as u16;
        }
        fill_rows(&mut mem, &mut s, rows);
        return s;
    }

    if mask & PAGE_BITS == 0 {
        // the plain main menu: no select yet, but its rows and models (a front end loads them before the select)
        if mask & MAIN_MENU_BIT != 0 {
            s.selectable = selectable;
            let rows = count(&mem, MENU_PLAYER_LIST_MAX2);
            fill_rows(&mut mem, &mut s, rows);
        }
        return s;
    }
    {
        s.mode = MODE_PAGE;
        s.flags |= FLAG_INPUT_READY;
        s.selectable = selectable;
        let pos = mem.read::<i32>(MENU_CURRENT_PLAYER_POS);
        s.cursor = if (0..i32::from(selectable)).contains(&pos) { pos as i8 } else { -1 };
        fill_rows(&mut mem, &mut s, selectable);
    }
    s
}

/// Encodes `s` into the fixed 96-byte `"FXPP"` v2 record.
#[must_use]
pub fn encode(s: &PickerState) -> [u8; BYTES] {
    let mut b = [0u8; BYTES];
    b[0..4].copy_from_slice(&MAGIC);
    b[4..6].copy_from_slice(&VERSION.to_le_bytes());
    b[6..8].copy_from_slice(&(BYTES as u16).to_le_bytes());
    b[8..12].copy_from_slice(&s.update.to_le_bytes());
    b[12] = s.mode;
    b[13] = s.flags;
    b[14] = s.rows;
    b[15] = s.selectable;
    b[16] = s.party_mask;
    b[17] = s.cursor as u8;
    b[18..20].copy_from_slice(&s.option.to_le_bytes());
    b[20..24].copy_from_slice(&s.ctrl_state.to_le_bytes());
    b[24..26].copy_from_slice(&s.target_mask.to_le_bytes());
    b[28..36].copy_from_slice(&s.players);
    b[36..44].copy_from_slice(&s.member_flags);
    for (i, m) in s.models.iter().enumerate() {
        b[44 + 2 * i..46 + 2 * i].copy_from_slice(&m.to_le_bytes());
    }
    for (i, m) in s.weapon_models.iter().enumerate() {
        b[64 + 2 * i..66 + 2 * i].copy_from_slice(&m.to_le_bytes());
    }
    for (i, m) in s.armour_models.iter().enumerate() {
        b[80 + 2 * i..82 + 2 * i].copy_from_slice(&m.to_le_bytes());
    }
    b
}

/// False while no character select (nor the main menu's rows) is up, so the observer and the ABI stay lock-free.
static OPEN: AtomicBool = AtomicBool::new(false);

fn newest() -> &'static Mutex<PickerState> {
    static STATE: OnceLock<Mutex<PickerState>> = OnceLock::new();
    STATE.get_or_init(Mutex::default)
}

/// Clears the cached state on game stop.
pub fn reset() {
    OPEN.store(false, Ordering::Release);
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = PickerState::default();
}

/// Whether a character select (or member page) was up on the newest update.
#[must_use]
pub fn is_open() -> bool {
    OPEN.load(Ordering::Acquire)
}

/// The newest update's state.
#[must_use]
pub fn state() -> PickerState {
    *newest().lock().unwrap_or_else(PoisonError::into_inner)
}

fn read_u32_arena(arena: &Arena, addr: u32) -> u32 {
    if !arena.is_mapped(addr, 4) {
        return 0;
    }
    let mut buf = [0u8; 4];
    arena.read_bytes(addr, &mut buf);
    u32::from_le_bytes(buf)
}

/// Registers the update-boundary observer: one mask read while no Triangle-menu page is up.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        if read_u32_arena(&arena, MENU_MAIN_MASK) & WATCHED_BITS == 0 {
            if OPEN.swap(false, Ordering::AcqRel) {
                *newest().lock().unwrap_or_else(PoisonError::into_inner) =
                    PickerState { update: snap.update, ..PickerState::default() };
            }
            return;
        }
        let s = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| read(&arena, snap.update)))
            .unwrap_or_else(|_| PickerState { update: snap.update, ..PickerState::default() });
        // a record is kept while a select is up, and while the main menu shows its rows (prefetch)
        let open = s.mode != MODE_NONE || s.rows > 0;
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
        fn party(&self, players: &[u8], list_max: i32, party_mask: i32) {
            self.u32(MENU_PLAYER_LIST_MAX2, players.len() as u32);
            self.u32(MENU_PLAYER_LIST_MAX, list_max as u32);
            self.u32(MENU_PLAYER_PARTY_MASK, party_mask as u32);
            for (i, &chr) in players.iter().enumerate() {
                self.u8(MENU_PLAYERS + i as u32, chr);
                self.u32(PLAYER_MODELS + 4 * u32::from(chr), u32::from(chr) + 1);
                self.u8(PLY_SAVE + u32::from(chr) * PLY_SAVE_SIZE + PLY_SAVE_FLAGS_OFF, 0x11);
            self.u8(PLY_SAVE + u32::from(chr) * PLY_SAVE_SIZE + PLY_SAVE_WEAPON_OFF, 0xff);
            self.u8(PLY_SAVE + u32::from(chr) * PLY_SAVE_SIZE + PLY_SAVE_ARMOUR_OFF, 0xff);
            }
        }
        fn main_state(&self, state: u32) {
            let rec = 0x00c5_b2b0;
            self.u32(MENU_SLOT_MAIN, rec);
            self.u32(rec + 0x1c, state);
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
    fn nothing_while_no_menu_and_only_rows_in_the_option_list() {
        let mem = Fake::default();
        assert_eq!(read(&mem, 1).mode, MODE_NONE);
        mem.u32(MENU_MAIN_MASK, MAIN_MENU_BIT);
        mem.main_state(5);
        mem.party(&[0, 1, 2], 3, 3);
        let s = read(&mem, 2);
        assert_eq!(s.mode, MODE_NONE);
        // the option list shows its rows (the front end loads their models before a select opens)
        assert_eq!(s.rows, 3);
        assert_eq!(s.players[..3], [0, 1, 2]);
        assert_eq!(s.cursor, -1);
    }

    #[test]
    fn the_member_select_lists_every_row_and_greys_past_list_max() {
        let mem = Fake::default();
        mem.u32(MENU_MAIN_MASK, MAIN_MENU_BIT);
        mem.main_state(CTRL_SELECT);
        // 7 rows drawn, the first 5 can be chosen
        mem.party(&[0, 4, 2, 1, 3, 5, 6], 5, 3);
        mem.u32(MENU_CURRENT_PLAYER_POS, 4);
        mem.u32(MENU_MAIN_MAX_OPTIONS, 9);
        mem.u32(MENU_MAIN_OPTION_CURSOR, 1);
        mem.u32(MENU_MAIN_OPTIONS + 8, 0x0002);
        let s = read(&mem, 7);
        assert_eq!(s.mode, MODE_SELECT);
        assert_eq!(s.flags, FLAG_INPUT_READY);
        assert_eq!((s.rows, s.selectable, s.party_mask, s.cursor), (7, 5, 3, 4));
        assert_eq!(s.option, 2);
        assert_eq!(&s.players[..7], &[0, 4, 2, 1, 3, 5, 6]);
        assert_eq!(s.players[7], 0xff);
        assert_eq!(s.models[1], 5, "the model comes from PLAYER_MODELS[character]");
        assert_eq!(s.member_flags[0], 0x11);

        // the ignore-join flag counts every row as selectable
        mem.u32(MENU_MAIN_IGNORE_JOIN, 1);
        assert_eq!(read(&mem, 8).selectable, 7);

        // state 6 is the select's first update: shown, not yet taking input
        mem.main_state(CTRL_SELECT_ENTER);
        assert_eq!(read(&mem, 9).flags & FLAG_INPUT_READY, 0);
    }

    #[test]
    fn the_target_window_wins_over_the_page_and_reads_its_cursor_and_mask() {
        let mem = Fake::default();
        mem.u32(MENU_MAIN_MASK, MAIN_MENU_BIT | ITEMS_BIT);
        mem.main_state(0x1b);
        mem.party(&[0, 1, 4, 2], 3, 3);
        let w = MENU_WINDOWS + 5 * MENU_WINDOW_SIZE;
        mem.u32(TARGET_WINDOW, w);
        mem.u8(w + 0x40, 1);
        mem.u32(w + 0xc, TARGET_WINDOW_CTRL);
        mem.u32(w + 0x28, TARGET_INPUT);
        mem.u16(w + 0x48, 2);
        mem.u8(ABILITY_SINGLE, 1);
        mem.u16(TARGET_MASK, 0b011);
        let s = read(&mem, 3);
        assert_eq!(s.mode, MODE_TARGET);
        assert_eq!(s.flags, FLAG_INPUT_READY | FLAG_SINGLE);
        assert_eq!((s.rows, s.selectable, s.cursor, s.target_mask), (3, 3, 2, 0b011));
        assert_eq!(&s.players[..3], &[0, 1, 4]);

        // an all-target command has no cursor
        mem.u8(ABILITY_SINGLE, 0);
        assert_eq!(read(&mem, 4).cursor, -1);

        // a window record that is not the target window's is not taken for it
        mem.u32(w + 0xc, 0x0012_3456);
        assert_eq!(read(&mem, 5).mode, MODE_NONE);

        // aeons: no party rows
        mem.u32(w + 0xc, TARGET_WINDOW_CTRL);
        mem.u32(w + 0x58, 1);
        let s = read(&mem, 6);
        assert_eq!(s.flags & FLAG_AEONS, FLAG_AEONS);
        assert_eq!(s.rows, 0);
    }

    #[test]
    fn a_member_page_reports_the_member_it_shows() {
        let mem = Fake::default();
        mem.u32(MENU_MAIN_MASK, 0x40);
        mem.party(&[0, 1, 4, 2, 3], 4, 3);
        mem.u32(MENU_CURRENT_PLAYER_POS, 3);
        let s = read(&mem, 10);
        assert_eq!(s.mode, MODE_PAGE);
        assert_eq!((s.rows, s.selectable, s.cursor), (4, 4, 3));
        mem.u32(MENU_CURRENT_PLAYER_POS, 9);
        assert_eq!(read(&mem, 11).cursor, -1);
    }

    #[test]
    fn counts_clamp_and_encode_lays_out_the_record() {
        let mem = Fake::default();
        mem.u32(MENU_MAIN_MASK, MAIN_MENU_BIT);
        mem.main_state(CTRL_SELECT);
        mem.party(&[0, 1, 2], 3, 9);
        mem.u32(MENU_PLAYER_LIST_MAX2, 99);
        mem.u32(MENU_PLAYER_LIST_MAX, 0xffff_fffc);
        let s = read(&mem, 12);
        assert_eq!((s.rows, s.selectable, s.party_mask), (MAX_ROWS as u8, 0, 3));

        let s = PickerState {
            update: 77,
            mode: MODE_TARGET,
            flags: FLAG_INPUT_READY | FLAG_SINGLE,
            rows: 3,
            selectable: 3,
            party_mask: 3,
            cursor: 1,
            option: 4,
            ctrl_state: 5,
            target_mask: 0x5,
            players: [0, 1, 4, 0xff, 0xff, 0xff, 0xff, 0xff],
            member_flags: [0x11, 0x11, 0x11, 0, 0, 0, 0, 0],
            models: [1, 2, 5, 0, 0, 0, 0, 0],
            weapon_models: [0x4001, 0x4013, 0x4037, 0, 0, 0, 0, 0],
            armour_models: [0x4009, 0x401b, 0, 0, 0, 0, 0, 0],
        };
        let b = encode(&s);
        assert_eq!(&b[0..4], b"FXPP");
        assert_eq!(u16::from_le_bytes([b[4], b[5]]), VERSION);
        assert_eq!(u16::from_le_bytes([b[6], b[7]]), BYTES as u16);
        assert_eq!(u32::from_le_bytes([b[8], b[9], b[10], b[11]]), 77);
        assert_eq!(&b[12..18], &[MODE_TARGET, 3, 3, 3, 3, 1]);
        assert_eq!(u16::from_le_bytes([b[18], b[19]]), 4);
        assert_eq!(u32::from_le_bytes([b[20], b[21], b[22], b[23]]), 5);
        assert_eq!(u16::from_le_bytes([b[24], b[25]]), 5);
        assert_eq!(&b[28..31], &[0, 1, 4]);
        assert_eq!(b[36], 0x11);
        assert_eq!(u16::from_le_bytes([b[48], b[49]]), 5);
        assert_eq!(u16::from_le_bytes([b[64], b[65]]), 0x4001);
        assert_eq!(u16::from_le_bytes([b[68], b[69]]), 0x4037);
        assert_eq!(u16::from_le_bytes([b[80], b[81]]), 0x4009);
        assert_eq!(u16::from_le_bytes([b[82], b[83]]), 0x401b);
        assert_eq!(encode(&PickerState::default())[17], 0xff, "no cursor encodes as -1");
    }

    #[test]
    fn reads_equipped_weapon_and_armour_models() {
        let mem = Fake::default();
        mem.u32(MENU_MAIN_MASK, MAIN_MENU_BIT);
        mem.main_state(CTRL_SELECT);
        mem.party(&[0, 1], 2, 2);
        // Set up g_Equipment table (base address from ffx_battle::save::bridge::EQUIPMENT).
        let eq_base = ffx_battle::save::bridge::EQUIPMENT.ptr(&Overlay::new(&mem)).addr;
        // Slot 3: Tidus weapon w001 (0x4001), used (byte +2 = 1)
        let s3 = eq_base + 3 * 22;
        mem.u8(s3 + 2, 1);
        mem.u16(s3 + 0xc, 0x4001);
        // Slot 7: Tidus armour w009 (0x4009), used
        let s7 = eq_base + 7 * 22;
        mem.u8(s7 + 2, 1);
        mem.u16(s7 + 0xc, 0x4009);
        // Slot 9: Yuna weapon w019 (0x4013), unused (byte +2 = 0) -> must read 0
        let s9 = eq_base + 9 * 22;
        mem.u8(s9 + 2, 0);
        mem.u16(s9 + 0xc, 0x4013);
        mem.u8(PLY_SAVE + PLY_SAVE_WEAPON_OFF, 3);
        mem.u8(PLY_SAVE + PLY_SAVE_ARMOUR_OFF, 7);
        mem.u8(PLY_SAVE + PLY_SAVE_SIZE + PLY_SAVE_WEAPON_OFF, 9);
        let s = read(&mem, 15);
        assert_eq!(s.weapon_models[0], 0x4001);
        assert_eq!(s.armour_models[0], 0x4009);
        assert_eq!(s.weapon_models[1], 0);
        assert_eq!(s.armour_models[1], 0);
    }
}
