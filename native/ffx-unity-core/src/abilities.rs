// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B152, abilities-page).

//! Read-only reader for FFX's Triangle-menu Abilities page (`MainMask` bit 2).
//!
//! `TkMenuCtrlAbility` (`0x008c60b0`) runs the page on the slot-2 record
//! (`g_TkMenuAbilityRecord`, state at `+0x1c`): 4 waits on the list window,
//! 7..=0xf open, run and close the target window, 5/6/0x10..=0x12 leave.
//! `MenuAbility_RefreshList(chr)` (`0x008c6800`) builds the list in
//! `g_TkMenuItemList` (`0x01597770`, 4-byte entries: `u16` command id, kind
//! byte 1, usable byte) with the row count at `0x0186a38c`. The list window
//! (`g_TkMenuItemWindow`, `0x0186a394`) is two columns (entry = column + 2 x
//! row): cursor row `i16 +0x48`, column `u32 +0x58`, top line `i16 +0x32`,
//! lines `u16 +0x30`, visible lines `u16 +0x3a`, control state `+0x28` (2 takes
//! input). The target window (`0x0186a39c`) has its cursor at `i16 +0x48`,
//! aeons with `+0x58` set, control state `+0x28` (5 takes input); the target
//! mask is `u16 0x0186a3a4`, one-target `u8 0x0186a391`, the recovery kind
//! `u8 0x0186a392` and the command `u16 0x0186a3a8`
//! (`MenuAbility_CommandTargetMask`, `0x008c6bc0`).
//!
//! Each row also carries what the command record says (`command.bin` through
//! the kernel pointer `0x0112a92c`): the menu category `+0x18`, the flags
//! byte `+0x22` (bit 6 usable outside battle on the party, bit 7 on aeons),
//! the recovery kind `+0x23` and the MP cost `+0x25`.
//!
//! Runs as an update-boundary observer on the game's main thread. While the
//! page is shut it stays lock-free and allocates nothing. Never writes to
//! guest memory.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

use crate::battle::{Overlay, Source};
use crate::formation::{read_help_bytes, read_u32_arena};

/// `g_TkMenuMainActiveMask`: bit `0x4` is slot 2 (the Abilities page).
pub(crate) const MENU_MAIN_MASK: u32 = 0x0184_08ec;
pub(crate) const ABILITY_BIT: u32 = 0x4;
/// `g_TkMenuSlots` (`0x01840888`): slot 2 is `g_TkMenuAbilityRecord`.
const MENU_SLOT_ABILITY: u32 = 0x0184_0888 + 8;
/// `g_TkMenuHelpMessage`: pointer to the current help string.
const MENU_HELP_MESSAGE: u32 = 0x0184_1c00;
/// `g_TkMenuPlayers` (8 `u8` character ids in menu order).
const MENU_PLAYERS: u32 = 0x0184_1c14;
const MENU_PLAYER_LIST_MAX: u32 = 0x0184_1c1c;
const MENU_PLAYER_LIST_MAX2: u32 = 0x0184_1c20;
/// The index of the menu's current character in `g_TkMenuPlayers`.
const MENU_CURRENT_PLAYER_POS: u32 = 0x0184_1c28;
/// `TkMenuMainGetIgnoreJoinFlag`: set, the member count is the second one.
const MENU_IGNORE_JOIN: u32 = 0x0184_0870;
/// `TkMenuGetSummonListMax`.
const MENU_SUMMON_LIST_MAX: u32 = 0x0184_1c50;
/// The menu's aeons (`u8` ids, `TkMenuGetSummonFromIndex`).
const MENU_SUMMONS: u32 = 0x0184_1c38;
/// `g_TkMenuItemList` and its row count (`MenuItem_GetRows`).
const MENU_ITEM_LIST: u32 = 0x0159_7770;
const MENU_ITEM_ROWS: u32 = 0x0186_a38c;
/// `g_TkMenuItemWindow` and the target window (pointers).
const ITEM_WINDOW: u32 = 0x0186_a394;
const TARGET_WINDOW: u32 = 0x0186_a39c;
const TARGET_SINGLE: u32 = 0x0186_a391;
const TARGET_KIND: u32 = 0x0186_a392;
const TARGET_MASK: u32 = 0x0186_a3a4;
const TARGET_COMMAND: u32 = 0x0186_a3a8;
/// The kernel's `command.bin` table pointer.
pub(crate) const COMMAND_TABLE: u32 = 0x0112_a92c;
/// `g_SaveData`'s `ply_save` array: HP `+0x1c`, MP `+0x20`, max HP `+0x24`, max MP `+0x28`.
const PLY_SAVE: u32 = 0x0113_205c;
const PLY_SAVE_SIZE: u32 = 0x94;
const MAX_PLY_SAVE: u8 = 18;

/// `TkMenuCtrlAbility` states.
const CTRL_LIST: u32 = 4;
const CTRL_TARGET_FIRST: u32 = 7;
const CTRL_TARGET_LAST: u32 = 0xf;
const CTRL_LAST: u32 = 0x12;
/// The list window's control state that reads the pad, and the target window's.
const LIST_INPUT: u32 = 2;
const TARGET_INPUT: u32 = 5;
const CTRL_TARGET_WAIT: u32 = 0xb;

/// Wire format constants (`native/include/ffx_unity_abilities.h`).
pub const MAGIC: [u8; 4] = *b"FXAB";
pub const VERSION: u16 = 1;
pub const HEADER_BYTES: usize = 80;
pub const HELP_BYTES: usize = crate::formation::HELP_BYTES;
pub const ROW_BYTES: usize = 8;
pub const MAX_ROWS: usize = 128;
pub const MAX_SUMMONS: usize = 16;
pub const BYTES: usize = HEADER_BYTES + HELP_BYTES + ROW_BYTES * MAX_ROWS;

/// Header flags (`ffx_unity_abilities.h`).
pub const FLAG_OPEN: u16 = 0x01;
pub const FLAG_LIST_READY: u16 = 0x02;
pub const FLAG_TARGET_OPEN: u16 = 0x04;
pub const FLAG_TARGET_READY: u16 = 0x08;
pub const FLAG_SINGLE_TARGET: u16 = 0x10;
pub const FLAG_AEONS: u16 = 0x20;

/// Row flags.
pub const ROW_USABLE: u8 = 0x01;

/// One list row: the command and what its record says.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct Row {
    pub id: u16,
    pub flags: u8,
    pub mp: u8,
    pub category: u8,
    pub command_flags: u8,
    pub recovery: u8,
}

/// Read-only snapshot of the Abilities page (fixed size, zero allocation).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct AbilitiesState {
    pub update: u32,
    pub flags: u16,
    pub chr: u8,
    pub members: u8,
    pub mp: u16,
    pub max_mp: u16,
    pub ctrl_state: u32,
    pub cursor_row: i16,
    pub column: u8,
    pub visible_lines: u8,
    pub top_line: i16,
    pub lines: u16,
    pub rows: u16,
    pub target_cursor: i8,
    pub target_kind: u8,
    pub target_mask: u16,
    pub command: u16,
    pub help_len: u8,
    pub targets: u8,
    pub player_pos: u8,
    pub players: [u8; 8],
    pub summons: [u8; MAX_SUMMONS],
    pub help: [u8; HELP_BYTES],
    pub row: [Row; MAX_ROWS],
}

impl Default for AbilitiesState {
    fn default() -> Self {
        Self {
            update: 0,
            flags: 0,
            chr: 0xff,
            members: 0,
            mp: 0,
            max_mp: 0,
            ctrl_state: 0,
            cursor_row: -1,
            column: 0,
            visible_lines: 0,
            top_line: 0,
            lines: 0,
            rows: 0,
            target_cursor: -1,
            target_kind: 0,
            target_mask: 0,
            command: 0,
            help_len: 0,
            targets: 0,
            player_pos: 0,
            players: [0xff; 8],
            summons: [0xff; MAX_SUMMONS],
            help: [0; HELP_BYTES],
            row: [Row::default(); MAX_ROWS],
        }
    }
}

fn command_record<S: Source>(mem: &Overlay<'_, S>, id: u16) -> Option<u32> {
    let table = mem.read::<u32>(COMMAND_TABLE);
    if table == 0 {
        return None;
    }
    let seg_count = mem.read::<i16>(table);
    if seg_count <= 0 || seg_count > 256 {
        return None;
    }
    let rec = ffx_kernel::bridge::excel_data(mem, i32::from(id & 0xfff), table).0;
    (rec != 0).then_some(rec)
}

fn clamp_u16(v: u32) -> u16 {
    u16::try_from(v).unwrap_or(u16::MAX)
}

/// Reads the Abilities page's state from guest memory (read-only).
#[must_use]
#[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // clamped counts
pub fn read<S: Source>(source: &S, update: u32) -> AbilitiesState {
    let mem = Overlay::new(source);
    let mut s = AbilitiesState {
        update,
        ..AbilitiesState::default()
    };
    if mem.read::<u32>(MENU_MAIN_MASK) & ABILITY_BIT == 0 {
        return s;
    }
    let rec = mem.read::<u32>(MENU_SLOT_ABILITY);
    if rec == 0 {
        return s;
    }
    let ctrl = mem.read::<u32>(rec.wrapping_add(0x1c));
    if ctrl > CTRL_LAST {
        return s;
    }
    s.ctrl_state = ctrl;
    s.flags |= FLAG_OPEN;

    // the member shown and its MP
    let max = if mem.read::<u32>(MENU_IGNORE_JOIN) != 0 {
        mem.read::<i32>(MENU_PLAYER_LIST_MAX2)
    } else {
        mem.read::<i32>(MENU_PLAYER_LIST_MAX)
    };
    s.members = max.clamp(0, 8) as u8;
    for (i, p) in s.players.iter_mut().enumerate() {
        *p = mem.read::<u8>(MENU_PLAYERS + i as u32);
    }
    let pos = mem.read::<u32>(MENU_CURRENT_PLAYER_POS).min(7);
    s.player_pos = pos as u8;
    s.chr = s.players[pos as usize];
    if s.chr < MAX_PLY_SAVE {
        let ply = PLY_SAVE + u32::from(s.chr) * PLY_SAVE_SIZE;
        s.mp = clamp_u16(mem.read::<u32>(ply + 0x20));
        s.max_mp = clamp_u16(mem.read::<u32>(ply + 0x28));
    }

    // the list
    let rows = mem.read::<u32>(MENU_ITEM_ROWS).min(MAX_ROWS as u32);
    s.rows = rows as u16;
    for i in 0..rows {
        let at = MENU_ITEM_LIST + 4 * i;
        let id = mem.read::<u16>(at);
        let r = &mut s.row[i as usize];
        r.id = id;
        if mem.read::<u8>(at + 3) != 0 {
            r.flags |= ROW_USABLE;
        }
        if let Some(cmd) = command_record(&mem, id) {
            r.category = mem.read::<u8>(cmd.wrapping_add(0x18));
            r.command_flags = mem.read::<u8>(cmd.wrapping_add(0x22));
            r.recovery = mem.read::<u8>(cmd.wrapping_add(0x23));
            r.mp = mem.read::<u8>(cmd.wrapping_add(0x25));
        }
    }
    let w = mem.read::<u32>(ITEM_WINDOW);
    if w != 0 {
        s.cursor_row = mem.read::<i16>(w.wrapping_add(0x48));
        s.column = u8::from(mem.read::<u32>(w.wrapping_add(0x58)) != 0);
        s.top_line = mem.read::<i16>(w.wrapping_add(0x32));
        let target_top = mem.read::<i16>(w.wrapping_add(0x34));
        s.lines = mem.read::<u16>(w.wrapping_add(0x30));
        s.visible_lines = mem.read::<u16>(w.wrapping_add(0x3a)).min(255) as u8;
        let scroll_timer = mem.read::<u16>(w.wrapping_add(0x46));
        if ctrl == CTRL_LIST
            && mem.read::<u32>(w.wrapping_add(0x28)) == LIST_INPUT
            && mem.read::<i8>(w.wrapping_add(0x45)) == 0
            && scroll_timer == 0
            && s.top_line == target_top
        {
            s.flags |= FLAG_LIST_READY;
        }
    }

    // the target window ("use on whom")
    if (CTRL_TARGET_FIRST..=CTRL_TARGET_LAST).contains(&ctrl) {
        s.flags |= FLAG_TARGET_OPEN;
        // state 7 is the update the game computes the mask and opens the window: its globals are
        // last cast's until 8
        let tw = mem.read::<u32>(TARGET_WINDOW);
        if tw != 0 && ctrl >= 8 {
            s.command = mem.read::<u16>(TARGET_COMMAND);
            s.target_mask = mem.read::<u16>(TARGET_MASK);
            s.target_kind = mem.read::<u8>(TARGET_KIND);
            if mem.read::<u8>(TARGET_SINGLE) != 0 {
                s.flags |= FLAG_SINGLE_TARGET;
            }
            let aeons = mem.read::<u32>(tw.wrapping_add(0x58)) != 0;
            if aeons {
                s.flags |= FLAG_AEONS;
                for (i, a) in s.summons.iter_mut().enumerate() {
                    *a = mem.read::<u8>(MENU_SUMMONS + i as u32);
                }
            }
            let n = if aeons {
                mem.read::<i32>(MENU_SUMMON_LIST_MAX)
            } else {
                max
            };
            s.targets = n.clamp(0, 16) as u8;
            s.target_cursor = mem.read::<i16>(tw.wrapping_add(0x48)).clamp(-1, 15) as i8;
            if ctrl == CTRL_TARGET_WAIT
                && mem.read::<u32>(tw.wrapping_add(0x28)) == TARGET_INPUT
                && mem.read::<i8>(tw.wrapping_add(0x45)) == 0
            {
                s.flags |= FLAG_TARGET_READY;
            }
        }
    }

    let help = mem.read::<u32>(MENU_HELP_MESSAGE);
    if help != 0 {
        s.help_len = read_help_bytes(&mem, help, &mut s.help);
    }
    s
}

/// Encodes `s` into the fixed `"FXAB"` v1 wire record.
#[must_use]
pub fn encode(s: &AbilitiesState) -> [u8; BYTES] {
    let mut b = [0u8; BYTES];
    b[0..4].copy_from_slice(&MAGIC);
    b[4..6].copy_from_slice(&VERSION.to_le_bytes());
    #[allow(clippy::cast_possible_truncation)] // 1232
    b[6..8].copy_from_slice(&(BYTES as u16).to_le_bytes());
    b[8..12].copy_from_slice(&s.update.to_le_bytes());
    b[12..14].copy_from_slice(&s.flags.to_le_bytes());
    b[14] = s.chr;
    b[15] = s.members;
    b[16..18].copy_from_slice(&s.mp.to_le_bytes());
    b[18..20].copy_from_slice(&s.max_mp.to_le_bytes());
    b[20..24].copy_from_slice(&s.ctrl_state.to_le_bytes());
    b[24..26].copy_from_slice(&s.cursor_row.to_le_bytes());
    b[26] = s.column;
    b[27] = s.visible_lines;
    b[28..30].copy_from_slice(&s.top_line.to_le_bytes());
    b[30..32].copy_from_slice(&s.lines.to_le_bytes());
    let rows = usize::from(s.rows).min(MAX_ROWS);
    #[allow(clippy::cast_possible_truncation)] // at most 128
    b[32..34].copy_from_slice(&(rows as u16).to_le_bytes());
    b[34] = s.target_cursor.to_le_bytes()[0];
    b[35] = s.target_kind;
    b[36..38].copy_from_slice(&s.target_mask.to_le_bytes());
    b[38..40].copy_from_slice(&s.command.to_le_bytes());
    let help_len = usize::from(s.help_len).min(HELP_BYTES);
    #[allow(clippy::cast_possible_truncation)] // at most 128
    {
        b[40] = help_len as u8;
    }
    b[41] = s.targets;
    b[42] = s.player_pos;
    b[48..56].copy_from_slice(&s.players);
    b[56..72].copy_from_slice(&s.summons);
    b[HEADER_BYTES..HEADER_BYTES + help_len].copy_from_slice(&s.help[..help_len]);
    for (i, r) in s.row.iter().take(rows).enumerate() {
        let at = HEADER_BYTES + HELP_BYTES + i * ROW_BYTES;
        b[at..at + 2].copy_from_slice(&r.id.to_le_bytes());
        b[at + 2] = r.flags;
        b[at + 3] = r.mp;
        b[at + 4] = r.category;
        b[at + 5] = r.command_flags;
        b[at + 6] = r.recovery;
    }
    b
}

/// Fast-path flag: false while the page is shut so the observer and ABI stay lock-free.
static ABILITIES_OPEN: AtomicBool = AtomicBool::new(false);

fn newest() -> &'static Mutex<AbilitiesState> {
    static STATE: OnceLock<Mutex<AbilitiesState>> = OnceLock::new();
    STATE.get_or_init(Mutex::default)
}

/// Clears cached state on game stop.
pub fn reset() {
    ABILITIES_OPEN.store(false, Ordering::Release);
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = AbilitiesState::default();
}

/// Whether the page was open on the newest game update.
#[must_use]
pub fn is_open() -> bool {
    ABILITIES_OPEN.load(Ordering::Acquire)
}

/// The newest update's state, encoded under the lock (no 1.2 KB struct copy out).
#[must_use]
pub fn encoded() -> [u8; BYTES] {
    encode(&newest().lock().unwrap_or_else(PoisonError::into_inner))
}

/// Registers the update-boundary observer that reads the page only while it is open.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        let open = read_u32_arena(&arena, MENU_MAIN_MASK) & ABILITY_BIT != 0
            && read_u32_arena(&arena, MENU_SLOT_ABILITY) != 0;
        if !open {
            if ABILITIES_OPEN.swap(false, Ordering::AcqRel) {
                *newest().lock().unwrap_or_else(PoisonError::into_inner) = AbilitiesState {
                    update: snap.update,
                    ..AbilitiesState::default()
                };
            }
            return;
        }
        let s = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| read(&arena, snap.update)))
            .unwrap_or_else(|_| AbilitiesState {
                update: snap.update,
                ..AbilitiesState::default()
            });
        let open = s.flags & FLAG_OPEN != 0;
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = s;
        ABILITIES_OPEN.store(open, Ordering::Release);
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::collections::HashMap;

    #[derive(Default)]
    struct Fake(RefCell<HashMap<u32, u8>>);

    const REC: u32 = 0x00c5_a320;
    const LIST_W: u32 = 0x0190_0000;
    const TARGET_W: u32 = 0x0190_0100;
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
        /// A command table of one segment, ids 0..=0xff, 0x60-byte records.
        fn table(&self) {
            self.u32(COMMAND_TABLE, TABLE);
            self.u16(TABLE, 1);
            let seg = TABLE + 8;
            self.u16(seg, 0);
            self.u16(seg + 2, 0xff);
            self.u16(seg + 4, 0x60);
            self.u16(seg + 6, 0);
            self.u32(seg + 8, 0x100);
        }
        fn command(&self, id: u16, category: u8, flags: u8, recovery: u8, mp: u8) {
            let rec = TABLE + 0x100 + u32::from(id & 0xfff) * 0x60;
            self.u8(rec + 0x18, category);
            self.u8(rec + 0x22, flags);
            self.u8(rec + 0x23, recovery);
            self.u8(rec + 0x25, mp);
        }
        fn open(&self, ctrl: u32, chr: u8, mp: u32, max_mp: u32) {
            self.u32(MENU_MAIN_MASK, 0x2 | ABILITY_BIT);
            self.u32(MENU_SLOT_ABILITY, REC);
            self.u32(REC + 0x1c, ctrl);
            self.put(MENU_PLAYERS, &[0, 1, chr, 0xff, 0xff, 0xff, 0xff, 0xff]);
            self.u32(MENU_PLAYER_LIST_MAX, 3);
            self.u32(MENU_CURRENT_PLAYER_POS, 2);
            let ply = PLY_SAVE + u32::from(chr) * PLY_SAVE_SIZE;
            self.u32(ply + 0x20, mp);
            self.u32(ply + 0x28, max_mp);
            self.u32(ITEM_WINDOW, LIST_W);
            self.u32(LIST_W + 0x28, LIST_INPUT);
            self.table();
        }
        fn rows(&self, rows: &[(u16, bool)]) {
            for (i, &(id, usable)) in (0u32..).zip(rows) {
                let at = MENU_ITEM_LIST + 4 * i;
                self.u16(at, id);
                self.u8(at + 2, 1);
                self.u8(at + 3, u8::from(usable));
            }
            self.u32(MENU_ITEM_ROWS, rows.len() as u32);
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
    fn shut_without_the_page_bit() {
        let mem = Fake::default();
        assert_eq!(read(&mem, 3).flags, 0);
        mem.open(4, 4, 10, 20);
        mem.u32(MENU_MAIN_MASK, 0x2); // only the main menu
        let s = read(&mem, 4);
        assert_eq!(s.flags, 0);
        assert_eq!(s.rows, 0);
        mem.u32(MENU_MAIN_MASK, 0x6);
        mem.u32(REC + 0x1c, 0x40); // not a TkMenuCtrlAbility state
        assert_eq!(read(&mem, 5).flags, 0);
    }

    #[test]
    fn reads_rows_with_cost_category_and_greying() {
        let mem = Fake::default();
        mem.open(CTRL_LIST, 1, 6, 20); // Yuna, 6 MP
        mem.command(0x302b, 2, 0x41, 2, 4); // Cure: field use, 4 MP
        mem.command(0x3033, 2, 0x05, 0, 5); // Esuna: battle only
        mem.command(0x3016, 14, 0x00, 0, 0); // Steal
        mem.rows(&[(0x302b, true), (0x3033, false), (0x3016, false)]);
        mem.u16(LIST_W + 0x48, 1);
        mem.u32(LIST_W + 0x58, 1);
        mem.u16(LIST_W + 0x30, 2);
        mem.u16(LIST_W + 0x3a, 9);
        let help = 0x0191_0000;
        mem.u32(MENU_HELP_MESSAGE, help);
        mem.put(help, &[0x41, 0x42, 0]);

        let s = read(&mem, 77);
        assert_eq!(s.flags, FLAG_OPEN | FLAG_LIST_READY);
        assert_eq!((s.chr, s.members, s.player_pos), (1, 3, 2));
        assert_eq!((s.mp, s.max_mp), (6, 20));
        assert_eq!(s.rows, 3);
        assert_eq!(s.row[0], Row { id: 0x302b, flags: ROW_USABLE, mp: 4, category: 2, command_flags: 0x41, recovery: 2 });
        assert_eq!(s.row[1].flags, 0);
        assert_eq!((s.row[1].mp, s.row[1].category), (5, 2));
        assert_eq!(s.row[2].category, 14);
        assert_eq!((s.cursor_row, s.column, s.lines, s.visible_lines), (1, 1, 2, 9));
        assert_eq!(&s.help[..usize::from(s.help_len)], &[0x41, 0x42]);

        // Use / Doublecast open another submenu (+0x17), while +0x18 holds their own Special category (14)
        mem.command(0x3017, 14, 0x00, 0, 0);
        mem.u8(TABLE + 0x100 + 0x17 * 0x60 + 0x17, 17);
        mem.command(0x3029, 14, 0x00, 0, 0);
        mem.u8(TABLE + 0x100 + 0x29 * 0x60 + 0x17, 1);
        mem.rows(&[(0x3017, false), (0x3029, false)]);
        let sub = read(&mem, 79);
        assert_eq!((sub.row[0].category, sub.row[1].category), (14, 14));

        // the list window still opening, scrolling, or already picked: open, not ready
        mem.u32(LIST_W + 0x28, 0);
        assert_eq!(read(&mem, 78).flags, FLAG_OPEN);
        mem.u32(LIST_W + 0x28, LIST_INPUT);
        mem.u16(LIST_W + 0x46, 3); // scroll timer active
        assert_eq!(read(&mem, 80).flags, FLAG_OPEN);
        mem.u16(LIST_W + 0x46, 0);
        mem.u16(LIST_W + 0x34, 2); // target top differs from top_line 0
        assert_eq!(read(&mem, 81).flags, FLAG_OPEN);
        mem.u16(LIST_W + 0x34, 0);
        mem.u8(LIST_W + 0x45, 1); // row already picked
        assert_eq!(read(&mem, 82).flags, FLAG_OPEN);
    }

    #[test]
    fn guards_wrapping_bad_pointers() {
        let mem = Fake::default();
        mem.open(CTRL_TARGET_WAIT, 1, 10, 20);
        mem.rows(&[(0x302b, true)]);
        mem.u32(ITEM_WINDOW, u32::MAX - 4);
        mem.u32(TARGET_WINDOW, u32::MAX - 8);
        mem.u32(MENU_HELP_MESSAGE, u32::MAX - 2);
        let s = read(&mem, 3);
        assert_ne!(s.flags & FLAG_OPEN, 0);
        assert_eq!(s.flags & (FLAG_LIST_READY | FLAG_TARGET_READY), 0);
    }

    #[test]
    fn reads_the_target_window() {
        let mem = Fake::default();
        mem.open(CTRL_TARGET_WAIT, 1, 30, 30);
        mem.rows(&[(0x302b, true)]);
        mem.u32(TARGET_WINDOW, TARGET_W);
        mem.u32(TARGET_W + 0x28, TARGET_INPUT);
        mem.u16(TARGET_W + 0x48, 2);
        mem.u16(TARGET_MASK, 0b101);
        mem.u8(TARGET_SINGLE, 1);
        mem.u8(TARGET_KIND, 1);
        mem.u16(TARGET_COMMAND, 0x302b);
        let s = read(&mem, 9);
        assert_eq!(s.flags, FLAG_OPEN | FLAG_TARGET_OPEN | FLAG_TARGET_READY | FLAG_SINGLE_TARGET);
        assert_eq!((s.targets, s.target_cursor, s.target_mask, s.command, s.target_kind), (3, 2, 0b101, 0x302b, 1));
        mem.u8(TARGET_W + 0x45, 1); // target already picked
        assert_eq!(read(&mem, 9).flags & FLAG_TARGET_READY, 0);
        mem.u8(TARGET_W + 0x45, 0);

        // aeons, and a state before the window exists
        mem.u32(TARGET_W + 0x58, 1);
        mem.u32(MENU_SUMMON_LIST_MAX, 5);
        mem.put(MENU_SUMMONS, &[8, 9, 10, 11, 12]);
        let s = read(&mem, 10);
        assert_ne!(s.flags & FLAG_AEONS, 0);
        assert_eq!(s.targets, 5);
        assert_eq!(&s.summons[..5], &[8, 9, 10, 11, 12]);
        mem.u32(REC + 0x1c, CTRL_TARGET_FIRST);
        let s = read(&mem, 11);
        assert_eq!(s.flags, FLAG_OPEN | FLAG_TARGET_OPEN);
        assert_eq!(s.target_cursor, -1);
    }

    #[test]
    fn clamps_rows_and_bad_tables() {
        let mem = Fake::default();
        mem.open(CTRL_LIST, 4, 0, 0);
        mem.u32(MENU_ITEM_ROWS, 0x200);
        mem.u16(TABLE, 0x7fff); // not a kernel table
        let s = read(&mem, 1);
        assert_eq!(usize::from(s.rows), MAX_ROWS);
        assert_eq!(s.row[0].mp, 0);
        mem.u32(MENU_CURRENT_PLAYER_POS, 99);
        mem.u8(MENU_PLAYERS + 7, 40);
        let s = read(&mem, 2);
        assert_eq!((s.player_pos, s.chr, s.mp), (7, 40, 0));
    }

    #[test]
    fn encodes_the_wire_record() {
        let mut s = AbilitiesState {
            update: 5,
            flags: FLAG_OPEN | FLAG_TARGET_OPEN,
            chr: 1,
            members: 3,
            mp: 70,
            max_mp: 300,
            ctrl_state: 0xb,
            cursor_row: 4,
            column: 1,
            visible_lines: 9,
            top_line: 2,
            lines: 12,
            rows: 2,
            target_cursor: 1,
            target_kind: 1,
            target_mask: 6,
            command: 0x302b,
            help_len: 1,
            targets: 3,
            player_pos: 2,
            players: [0, 4, 1, 0xff, 0xff, 0xff, 0xff, 0xff],
            ..AbilitiesState::default()
        };
        s.help[0] = 0x50;
        s.row[1] = Row { id: 0x3033, flags: 0, mp: 5, category: 2, command_flags: 5, recovery: 3 };
        s.summons[0] = 8;
        let b = encode(&s);
        assert_eq!(&b[0..4], b"FXAB");
        assert_eq!(b[56], 8);
        assert_eq!(u16::from_le_bytes([b[6], b[7]]) as usize, BYTES);
        assert_eq!(u32::from_le_bytes([b[8], b[9], b[10], b[11]]), 5);
        assert_eq!((b[14], b[15]), (1, 3));
        assert_eq!(u16::from_le_bytes([b[18], b[19]]), 300);
        assert_eq!(i16::from_le_bytes([b[24], b[25]]), 4);
        assert_eq!((b[26], b[27]), (1, 9));
        assert_eq!(u16::from_le_bytes([b[32], b[33]]), 2);
        assert_eq!((b[34], b[35]), (1, 1));
        assert_eq!(u16::from_le_bytes([b[38], b[39]]), 0x302b);
        assert_eq!((b[40], b[41], b[42]), (1, 3, 2));
        assert_eq!(&b[48..51], &[0, 4, 1]);
        assert_eq!(b[HEADER_BYTES], 0x50);
        let r = HEADER_BYTES + HELP_BYTES + ROW_BYTES;
        assert_eq!(&b[r..r + 7], &[0x33, 0x30, 0, 5, 2, 5, 3]);
    }
}
