// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B117, formation).

//! Read-only reader for FFX's Triangle-menu Formation page (option menu id 6).
//!
//! Formation is not a separate menu slot in `g_TkMenuMainActiveMask`: while it
//! is open, the active mask keeps bit `0x2` (slot 1, `g_TkMenuMainRecord`), and
//! `TkMenuCtrlMain` (`0x008e0350`) runs in states `0x0a..=0x18` on record `+0x1c`.
//! The cursor and pending first pick live in `g_TkMenuMainSwapFrom` (`0x0187155c`)
//! and `g_TkMenuMainSwapTo` (`0x01871560`), and the row order in `g_TkMenuPlayers`
//! (`0x01841c14`) with counts `g_TkMenuPlayerPartyMask` (`0x01841c24`, active
//! frontline), `g_TkMenuPlayerListMax` (`0x01841c1c`, active + reserve), and
//! `g_TkMenuPlayerListMax2` (`0x01841c20`, total rows including temporarily
//! separated joined members).
//!
//! Runs as an update-boundary observer on the game's main thread. While the
//! main menu is closed or not in Formation states, it stays lock-free and
//! allocates nothing. Never writes to guest memory.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

use crate::battle::{Overlay, Source};

/// `g_TkMenuMainActiveMask`: bit `0x2` is slot 1 (main field menu).
const MENU_MAIN_MASK: u32 = 0x0184_08ec;
const MAIN_MENU_BIT: u32 = 0x2;
/// `g_TkMenuSlots` (`0x01840888`, 25 `u32` pointers): slot 1 is `g_TkMenuMainRecord`.
const MENU_SLOT_MAIN: u32 = 0x0184_0888 + 4;
/// `g_TkMenuHelpMessage` (`0x01841c00`): pointer to the current help string.
const MENU_HELP_MESSAGE: u32 = 0x0184_1c00;
/// `g_TkMenuPlayers` (`0x01841c14`, 8 `u8` character ids in menu row order).
const MENU_PLAYERS: u32 = 0x0184_1c14;
/// `g_TkMenuPlayerListMax` (`0x01841c1c`, `i32` active + reserve count).
const MENU_PLAYER_LIST_MAX: u32 = 0x0184_1c1c;
/// `g_TkMenuPlayerListMax2` (`0x01841c20`, `i32` total listed rows).
const MENU_PLAYER_LIST_MAX2: u32 = 0x0184_1c20;
/// `g_TkMenuPlayerPartyMask` (`0x01841c24`, `i32` leading active frontline rows).
const MENU_PLAYER_PARTY_MASK: u32 = 0x0184_1c24;
/// `g_TkMenuMainSwapFrom` (`0x0187155c`, `i32`): cursor in state `0x0e`, pending pick in `0x14`.
const MENU_MAIN_SWAP_FROM: u32 = 0x0187_155c;
/// `g_TkMenuMainSwapTo` (`0x01871560`, `i32`): `-1` in state `0x0e`, cursor in `0x14`.
const MENU_MAIN_SWAP_TO: u32 = 0x0187_1560;
/// `g_SaveData`'s `ply_save` array (`0x0113205c`, stride `0x94`, flags at `+0x2c`).
const PLY_SAVE: u32 = 0x0113_205c;
const PLY_SAVE_SIZE: u32 = 0x94;
const PLY_SAVE_FLAGS_OFF: u32 = 0x2c;
const MAX_PLY_SAVE: u8 = 18;

/// `TkMenuCtrlMain` Formation states (`0x0a..=0x18`).
const CTRL_FORMATION_FIRST: u32 = 0x0a;
const CTRL_FORMATION_LAST: u32 = 0x18;
const CTRL_PICK_FIRST: u32 = 0x0e;
const CTRL_PICK_SECOND: u32 = 0x14;

/// Wire format constants (`native/include/ffx_unity_formation.h`).
pub const MAGIC: [u8; 4] = *b"FXFM";
pub const VERSION: u16 = 1;
pub const BYTES: usize = 192;
pub const MAX_ROWS: usize = 8;
pub const HELP_BYTES: usize = 128;

/// Header flags (`ffx_unity_formation.h`).
pub const FLAG_OPEN: u16 = 0x01;
pub const FLAG_INPUT_READY: u16 = 0x02;
pub const FLAG_PICKING_SECOND: u16 = 0x04;

/// Read-only snapshot of FFX's Formation page (fixed size, zero allocation).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct FormationState {
    pub update: u32,
    pub flags: u16,
    pub list_max: u8,
    pub list_max2: u8,
    pub party_mask: u8,
    pub help_len: u8,
    pub ctrl_state: u32,
    pub swap_from: i32,
    pub swap_to: i32,
    pub players: [u8; MAX_ROWS],
    pub member_flags: [u8; MAX_ROWS],
    pub help: [u8; HELP_BYTES],
}

impl Default for FormationState {
    fn default() -> Self {
        Self {
            update: 0,
            flags: 0,
            list_max: 0,
            list_max2: 0,
            party_mask: 0,
            help_len: 0,
            ctrl_state: 0,
            swap_from: -1,
            swap_to: -1,
            players: [0xff; MAX_ROWS],
            member_flags: [0; MAX_ROWS],
            help: [0; HELP_BYTES],
        }
    }
}

pub(crate) fn read_help_bytes<S: Source>(mem: &Overlay<'_, S>, addr: u32, out: &mut [u8; HELP_BYTES]) -> u8 {
    if addr == 0 {
        return 0;
    }
    let mut i = 0usize;
    while i < HELP_BYTES {
        let len = ffx_system::msg::skip_code(|j| {
            let at = i + (j as usize);
            if at < HELP_BYTES {
                mem.read::<u8>(addr.wrapping_add(at as u32))
            } else {
                0
            }
        }) as usize;
        if len == 0 || i + len > HELP_BYTES {
            break;
        }
        for k in 0..len {
            out[i + k] = mem.read::<u8>(addr.wrapping_add((i + k) as u32));
        }
        i += len;
    }
    i as u8
}

/// Reads the Formation page's state from guest memory (read-only).
#[must_use]
pub fn read<S: Source>(source: &S, update: u32) -> FormationState {
    let mem = Overlay::new(source);
    let mut s = FormationState {
        update,
        ..FormationState::default()
    };

    let mask = mem.read::<u32>(MENU_MAIN_MASK);
    if (mask & MAIN_MENU_BIT) == 0 {
        return s;
    }
    let ctrl_ptr = mem.read::<u32>(MENU_SLOT_MAIN);
    if ctrl_ptr == 0 {
        return s;
    }
    let ctrl_state = mem.read::<u32>(ctrl_ptr.wrapping_add(0x1c));
    if !(CTRL_FORMATION_FIRST..=CTRL_FORMATION_LAST).contains(&ctrl_state) {
        return s;
    }

    s.ctrl_state = ctrl_state;
    s.flags |= FLAG_OPEN;
    if ctrl_state == CTRL_PICK_FIRST || ctrl_state == CTRL_PICK_SECOND {
        s.flags |= FLAG_INPUT_READY;
    }

    s.swap_from = mem.read::<i32>(MENU_MAIN_SWAP_FROM);
    s.swap_to = mem.read::<i32>(MENU_MAIN_SWAP_TO);
    if s.swap_to >= 0 {
        s.flags |= FLAG_PICKING_SECOND;
    }

    let list_max2 = mem.read::<i32>(MENU_PLAYER_LIST_MAX2).clamp(0, MAX_ROWS as i32) as u8;
    let list_max = (mem.read::<i32>(MENU_PLAYER_LIST_MAX).clamp(0, MAX_ROWS as i32) as u8).min(list_max2);
    let party_mask = mem
        .read::<i32>(MENU_PLAYER_PARTY_MASK)
        .clamp(0, i32::from(list_max.min(3))) as u8;

    s.list_max = list_max;
    s.list_max2 = list_max2;
    s.party_mask = party_mask;

    for i in 0..usize::from(list_max2) {
        let chr = mem.read::<u8>(MENU_PLAYERS.wrapping_add(i as u32));
        s.players[i] = chr;
        if chr < MAX_PLY_SAVE {
            let at = PLY_SAVE
                .wrapping_add(u32::from(chr).wrapping_mul(PLY_SAVE_SIZE))
                .wrapping_add(PLY_SAVE_FLAGS_OFF);
            s.member_flags[i] = mem.read::<u8>(at);
        }
    }

    let help_ptr = mem.read::<u32>(MENU_HELP_MESSAGE);
    if help_ptr != 0 {
        s.help_len = read_help_bytes(&mem, help_ptr, &mut s.help);
    }

    s
}

/// Encodes `s` into the fixed 192-byte `"FXFM"` v1 wire record.
#[must_use]
pub fn encode(s: &FormationState) -> [u8; BYTES] {
    let mut b = [0u8; BYTES];
    b[0..4].copy_from_slice(&MAGIC);
    b[4..6].copy_from_slice(&VERSION.to_le_bytes());
    b[6..8].copy_from_slice(&(BYTES as u16).to_le_bytes());
    b[8..12].copy_from_slice(&s.update.to_le_bytes());
    b[12..14].copy_from_slice(&s.flags.to_le_bytes());
    b[14] = s.list_max;
    b[15] = s.list_max2;
    b[16] = s.party_mask;
    let help_len = usize::from(s.help_len).min(HELP_BYTES);
    b[17] = help_len as u8;
    b[20..24].copy_from_slice(&s.ctrl_state.to_le_bytes());
    b[24..28].copy_from_slice(&s.swap_from.to_le_bytes());
    b[28..32].copy_from_slice(&s.swap_to.to_le_bytes());
    b[32..40].copy_from_slice(&s.players);
    b[40..48].copy_from_slice(&s.member_flags);
    b[64..64 + help_len].copy_from_slice(&s.help[..help_len]);
    b
}

/// Fast-path flag: false while Formation is closed so the observer and ABI stay lock-free.
static FORMATION_OPEN: AtomicBool = AtomicBool::new(false);

fn newest() -> &'static Mutex<FormationState> {
    static STATE: OnceLock<Mutex<FormationState>> = OnceLock::new();
    STATE.get_or_init(Mutex::default)
}

/// Clears cached Formation state on game stop.
pub fn reset() {
    FORMATION_OPEN.store(false, Ordering::Release);
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = FormationState::default();
}

/// Whether Formation was open on the newest game update.
#[must_use]
pub fn is_open() -> bool {
    FORMATION_OPEN.load(Ordering::Acquire)
}

/// The newest update's Formation state.
#[must_use]
pub fn state() -> FormationState {
    *newest().lock().unwrap_or_else(PoisonError::into_inner)
}

pub(crate) fn read_u32_arena(arena: &Arena, addr: u32) -> u32 {
    if !arena.is_mapped(addr, 4) {
        return 0;
    }
    let mut buf = [0u8; 4];
    arena.read_bytes(addr, &mut buf);
    u32::from_le_bytes(buf)
}

/// Registers the update-boundary observer that reads Formation state only while open.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        let mask = read_u32_arena(&arena, MENU_MAIN_MASK);
        let in_formation = if (mask & MAIN_MENU_BIT) != 0 {
            let ctrl_ptr = read_u32_arena(&arena, MENU_SLOT_MAIN);
            if ctrl_ptr != 0 {
                let ctrl_state = read_u32_arena(&arena, ctrl_ptr.wrapping_add(0x1c));
                (CTRL_FORMATION_FIRST..=CTRL_FORMATION_LAST).contains(&ctrl_state)
            } else {
                false
            }
        } else {
            false
        };
        if !in_formation {
            if FORMATION_OPEN.swap(false, Ordering::AcqRel) {
                *newest().lock().unwrap_or_else(PoisonError::into_inner) = FormationState {
                    update: snap.update,
                    ..FormationState::default()
                };
            }
            return;
        }
        let s = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            read(&arena, snap.update)
        }))
        .unwrap_or_else(|_| FormationState {
            update: snap.update,
            ..FormationState::default()
        });
        let open = (s.flags & FLAG_OPEN) != 0;
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = s;
        FORMATION_OPEN.store(open, Ordering::Release);
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::collections::HashMap;

    const PLY_FLAG_JOIN: u8 = 0x01;
    const PLY_FLAG_FIX: u8 = 0x04;
    const PLY_FLAG_JOINED: u8 = 0x10;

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
        fn u32(&self, at: u32, v: u32) {
            self.put(at, &v.to_le_bytes());
        }
        fn i32(&self, at: u32, v: i32) {
            self.put(at, &v.to_le_bytes());
        }
        fn set_ply_flags(&self, chr: u8, flags: u8) {
            let at = PLY_SAVE + u32::from(chr) * PLY_SAVE_SIZE + PLY_SAVE_FLAGS_OFF;
            self.u8(at, flags);
        }
        fn open_formation(
            &self,
            ctrl_state: u32,
            players: &[u8],
            party_mask: i32,
            list_max: i32,
            swap_from: i32,
            swap_to: i32,
        ) {
            let main_rec = 0x00c5_b2b0u32;
            self.u32(MENU_MAIN_MASK, MAIN_MENU_BIT);
            self.u32(MENU_SLOT_MAIN, main_rec);
            self.u32(main_rec + 0x1c, ctrl_state);
            self.i32(MENU_PLAYER_PARTY_MASK, party_mask);
            self.i32(MENU_PLAYER_LIST_MAX, list_max);
            self.i32(MENU_PLAYER_LIST_MAX2, players.len() as i32);
            self.i32(MENU_MAIN_SWAP_FROM, swap_from);
            self.i32(MENU_MAIN_SWAP_TO, swap_to);
            for (i, &chr) in players.iter().enumerate() {
                self.u8(MENU_PLAYERS + i as u32, chr);
            }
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
    fn closed_when_main_menu_not_in_formation() {
        let mem = Fake::default();
        // Main menu closed.
        let s = read(&mem, 10);
        assert_eq!(s.flags, 0);
        assert_eq!(s.list_max2, 0);

        // Main menu on option list (state 5).
        mem.open_formation(5, &[0, 1, 4], 3, 3, -1, -1);
        let s = read(&mem, 11);
        assert_eq!(s.flags, 0);
        assert_eq!(s.ctrl_state, 0);
    }

    #[test]
    fn reads_picking_first_and_second_states_with_flags() {
        let mem = Fake::default();
        // 5 rows: active 3 (0, 1, 4), reserve 1 (3), separated 1 (5).
        mem.open_formation(CTRL_PICK_FIRST, &[0, 1, 4, 3, 5], 3, 4, 1, -1);
        mem.set_ply_flags(0, PLY_FLAG_JOIN | PLY_FLAG_FIX | PLY_FLAG_JOINED); // Tidus locked
        mem.set_ply_flags(1, PLY_FLAG_JOIN | PLY_FLAG_JOINED);
        mem.set_ply_flags(4, PLY_FLAG_JOIN | PLY_FLAG_JOINED);
        mem.set_ply_flags(3, PLY_FLAG_JOIN | PLY_FLAG_JOINED);
        mem.set_ply_flags(5, PLY_FLAG_JOINED); // Lulu temporarily absent
        let help_addr = 0x0190_0000u32;
        mem.u32(MENU_HELP_MESSAGE, help_addr);
        mem.put(help_addr, &[0x32, 0x33, 0x34, 0x00]);

        let s = read(&mem, 42);
        assert_eq!(s.update, 42);
        assert_eq!(s.flags, FLAG_OPEN | FLAG_INPUT_READY);
        assert_eq!(s.ctrl_state, CTRL_PICK_FIRST);
        assert_eq!(s.party_mask, 3);
        assert_eq!(s.list_max, 4);
        assert_eq!(s.list_max2, 5);
        assert_eq!(s.swap_from, 1);
        assert_eq!(s.swap_to, -1);
        assert_eq!(&s.players[..5], &[0, 1, 4, 3, 5]);
        assert_eq!(&s.players[5..], &[0xff, 0xff, 0xff]);
        assert_eq!(s.member_flags[0], PLY_FLAG_JOIN | PLY_FLAG_FIX | PLY_FLAG_JOINED);
        assert_eq!(s.member_flags[4], PLY_FLAG_JOINED);
        assert_eq!(s.help_len, 3);
        assert_eq!(&s.help[..3], &[0x32, 0x33, 0x34]);

        // Picking second: swap_from = 1, swap_to = 3, state 0x14.
        mem.open_formation(CTRL_PICK_SECOND, &[0, 1, 4, 3, 5], 3, 4, 1, 3);
        let s2 = read(&mem, 43);
        assert_eq!(s2.flags, FLAG_OPEN | FLAG_INPUT_READY | FLAG_PICKING_SECOND);
        assert_eq!(s2.swap_from, 1);
        assert_eq!(s2.swap_to, 3);

        // Transition state 0x0c: open, not input_ready.
        mem.open_formation(0x0c, &[0, 1, 4, 3, 5], 3, 4, 1, -1);
        let s3 = read(&mem, 44);
        assert_eq!(s3.flags, FLAG_OPEN);
    }

    #[test]
    fn encodes_wire_header_and_fields() {
        let mut s = FormationState {
            update: 99,
            flags: FLAG_OPEN | FLAG_INPUT_READY | FLAG_PICKING_SECOND,
            list_max: 6,
            list_max2: 7,
            party_mask: 3,
            help_len: 2,
            ctrl_state: CTRL_PICK_SECOND,
            swap_from: 0,
            swap_to: 4,
            players: [0, 1, 2, 3, 4, 5, 6, 0xff],
            member_flags: [0x15, 0x11, 0x11, 0x11, 0x11, 0x11, 0x10, 0],
            help: [0; HELP_BYTES],
        };
        s.help[0] = 0x50;
        s.help[1] = 0x51;

        let b = encode(&s);
        assert_eq!(&b[0..4], b"FXFM");
        assert_eq!(u16::from_le_bytes([b[4], b[5]]), VERSION);
        assert_eq!(u16::from_le_bytes([b[6], b[7]]), BYTES as u16);
        assert_eq!(u32::from_le_bytes([b[8], b[9], b[10], b[11]]), 99);
        assert_eq!(u16::from_le_bytes([b[12], b[13]]), s.flags);
        assert_eq!(b[14], 6);
        assert_eq!(b[15], 7);
        assert_eq!(b[16], 3);
        assert_eq!(b[17], 2);
        assert_eq!(u32::from_le_bytes([b[20], b[21], b[22], b[23]]), CTRL_PICK_SECOND);
        assert_eq!(i32::from_le_bytes([b[24], b[25], b[26], b[27]]), 0);
        assert_eq!(i32::from_le_bytes([b[28], b[29], b[30], b[31]]), 4);
        assert_eq!(&b[32..40], &s.players);
        assert_eq!(&b[40..48], &s.member_flags);
        assert_eq!(&b[64..66], &[0x50, 0x51]);
    }

    #[test]
    fn clamps_counts_and_out_of_range_member_ids() {
        let mem = Fake::default();
        // Corrupt/mid-init memory: party_mask (3) > list_max (2) < list_max2 (5), plus chr >= MAX_PLY_SAVE.
        mem.open_formation(CTRL_PICK_FIRST, &[0, 1, 25, 0xff, 5], 3, 2, 0, -1);
        mem.set_ply_flags(0, PLY_FLAG_JOIN | PLY_FLAG_JOINED);
        mem.set_ply_flags(1, PLY_FLAG_JOIN | PLY_FLAG_JOINED);
        mem.set_ply_flags(5, PLY_FLAG_JOINED);

        let s = read(&mem, 55);
        assert_eq!(s.list_max2, 5);
        assert_eq!(s.list_max, 2);
        assert_eq!(s.party_mask, 2, "party_mask must not exceed list_max");
        assert_eq!(s.players[2], 25);
        assert_eq!(s.member_flags[2], 0, "chr >= 18 must not read past ply_save");
        assert_eq!(s.players[3], 0xff);
        assert_eq!(s.member_flags[3], 0);

        // Overflowing counts (> MAX_ROWS or negative) clamp safely.
        mem.i32(MENU_PLAYER_LIST_MAX2, 99);
        mem.i32(MENU_PLAYER_LIST_MAX, -4);
        mem.i32(MENU_PLAYER_PARTY_MASK, 9);
        let s2 = read(&mem, 56);
        assert_eq!(s2.list_max2, MAX_ROWS as u8);
        assert_eq!(s2.list_max, 0);
        assert_eq!(s2.party_mask, 0);
    }
}
