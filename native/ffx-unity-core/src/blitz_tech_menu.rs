// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B389, blitz-tech-menu): read-only state of bltz0200's Set Techs menu.
//
// Reads the chosen player's current HP (v61, after deducting passive tech costs), base HP (v60),
// 3 key techniques (v118), 5 equipped tech slots (v15) and slot count (v16), learned bitmasks
// (v10/v11), uncovered bitmasks (v86/v87), tech HP cost table (v120[0..=60]), page (v81 / window 4
// message 33 vs 34), edit slot (v75), and window 4's cursor. Zero heap allocations, strictly
// read-only.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, OnceLock, PoisonError};

use crate::battle::Source;
use crate::blitz::{BlitzState, FLAG_SETUP, SetupVars, window_cursor};

/// Wire format constants (`native/include/ffx_unity_blitz.h`, `ffxu_blitz_tech_menu`).
pub const MAGIC: [u8; 4] = *b"FXBT";
pub const VERSION: u16 = 1;
pub const KEY_TECHS: usize = 3;
pub const EQUIPPED: usize = 5;
pub const TECH_COSTS: usize = 61;
pub const BYTES: usize = 172;

/// Flags in `BlitzTechMenu::flags`.
pub const FLAG_ACTIVE: u8 = 0x01;
pub const FLAG_GRID_OPEN: u8 = 0x02;
pub const FLAG_SLOTS_OPEN: u8 = 0x04;
pub const FLAG_PAGE2: u8 = 0x08;

/// `bltz0200` message indices for Set Techs.
pub const MSG_TECH_SLOTS_FIRST: u8 = 22;
pub const MSG_TECH_SLOTS_LAST: u8 = 26;
pub const MSG_TECH_GRID_P1: u8 = 33;
pub const MSG_TECH_GRID_P2: u8 = 34;

/// `bltz0200` variable numbers (verified against shipped `bltz0200.ebp`).
pub mod var_id {
    /// `i32[60]` st0 `+0x1000`: learned techniques page 1 (bit `id` for tech `1..=30`).
    pub const LEARNED_P1: u32 = 10;
    /// `i32[60]` st0 `+0x10f0`: learned techniques page 2 (bit `id - 30` for tech `31..=60`).
    pub const LEARNED_P2: u32 = 11;
    /// `u8[300]` st0 `+0x1266`: equipped techniques (`player * 5 + slot`).
    pub const EQUIPPED: u32 = 15;
    /// `u8[60]` st0 `+0x1392`: unlocked tech slots per player (`0..=5`).
    pub const SLOT_COUNT: u32 = 16;
    /// `i32[16]` st6 `+0x0040`: base HP per team slot.
    pub const BASE_HP: u32 = 60;
    /// `i32[16]` st6 `+0x0080`: current HP per team slot (base HP minus equipped passive tech costs).
    pub const CURRENT_HP: u32 = 61;
    /// `i32[1]` st6 `+0x0360`: chosen team slot (`0..5`).
    pub const CHOSEN_SLOT: u32 = 74;
    /// `i32[1]` st6 `+0x0364`: tech slot currently being edited (`0..4`).
    pub const EDIT_SLOT: u32 = 75;
    /// `i32[1]` st6 `+0x03a8`: tech selection page (`0` = 1..30, `1` = 31..60).
    pub const PAGE: u32 = 81;
    /// `i32[16]` st6 `+0x03f4`: player id per team slot (`0..59`).
    pub const PLAYER: u32 = 85;
    /// `i32[16]` st6 `+0x0434`: uncovered/learnable techniques page 1 per team slot.
    pub const UNCOVERED_P1: u32 = 86;
    /// `i32[16]` st6 `+0x0474`: uncovered/learnable techniques page 2 per team slot.
    pub const UNCOVERED_P2: u32 = 87;
    /// `i32[180]` st4 `+0x11060`: key techniques (`player * 3 + 0..3`).
    pub const KEY_TECHS: u32 = 118;
    /// `i32[61]` st4 `+0x11514`: technique HP costs (`0..=60`).
    pub const TECH_COSTS: u32 = 120;
}

/// Read-only snapshot of `bltz0200`'s Set Techs menu (fixed size, zero heap allocations).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct BlitzTechMenu {
    pub update: u32,
    pub flags: u8,
    pub slot: u8,
    pub player: u8,
    pub edit_slot: u8,
    pub page: u8,
    pub slot_count: u8,
    pub cursor: i8,
    pub base_hp: i16,
    pub current_hp: i16,
    pub key_techs: [u8; KEY_TECHS],
    pub equipped: [u8; EQUIPPED],
    pub learned_p1: u32,
    pub learned_p2: u32,
    pub uncovered_p1: u32,
    pub uncovered_p2: u32,
    pub tech_costs: [i16; TECH_COSTS],
}

impl Default for BlitzTechMenu {
    fn default() -> Self {
        Self {
            update: 0,
            flags: 0,
            slot: 0xff,
            player: 0xff,
            edit_slot: 0xff,
            page: 0,
            slot_count: 0,
            cursor: -1,
            base_hp: 0,
            current_hp: 0,
            key_techs: [0; KEY_TECHS],
            equipped: [0; EQUIPPED],
            learned_p1: 0,
            learned_p2: 0,
            uncovered_p1: 0,
            uncovered_p2: 0,
            tech_costs: [0; TECH_COSTS],
        }
    }
}

static ACTIVE: AtomicBool = AtomicBool::new(false);

fn newest() -> &'static Mutex<BlitzTechMenu> {
    static STATE: OnceLock<Mutex<BlitzTechMenu>> = OnceLock::new();
    STATE.get_or_init(|| Mutex::new(BlitzTechMenu::default()))
}

pub fn store(s: BlitzTechMenu) {
    let active = (s.flags & FLAG_ACTIVE) != 0;
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = s;
    ACTIVE.store(active, Ordering::Release);
}

pub fn clear(update: u32) {
    if ACTIVE.swap(false, Ordering::AcqRel) {
        *newest().lock().unwrap_or_else(PoisonError::into_inner) =
            BlitzTechMenu { update, ..BlitzTechMenu::default() };
    }
}

pub fn reset() {
    ACTIVE.store(false, Ordering::Release);
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = BlitzTechMenu::default();
}

#[must_use]
pub fn is_active() -> bool {
    ACTIVE.load(Ordering::Acquire)
}

#[must_use]
pub fn state() -> BlitzTechMenu {
    *newest().lock().unwrap_or_else(PoisonError::into_inner)
}

#[allow(clippy::cast_possible_truncation)] // clamped first
fn clamp_i16(v: Option<i32>) -> i16 {
    v.map_or(0, |x| x.clamp(-32768, 32767) as i16)
}

#[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // range-checked first
fn tech_id(v: Option<i32>) -> u8 {
    match v {
        Some(id) if (1..=60).contains(&id) => id as u8,
        _ => 0,
    }
}

/// Reads `bltz0200`'s Set Techs state from guest memory (read-only, zero heap allocation).
#[must_use]
pub fn read<S: Source>(src: &S, blitz: &BlitzState) -> BlitzTechMenu {
    let mut out = BlitzTechMenu { update: blitz.update, ..BlitzTechMenu::default() };
    if (blitz.flags & FLAG_SETUP) == 0 {
        return out;
    }
    let w4 = blitz.window_msg[4];
    let w0 = blitz.window_msg[0];
    let grid_p1 = w4 == MSG_TECH_GRID_P1;
    let grid_p2 = w4 == MSG_TECH_GRID_P2;
    let grid_open = grid_p1 || grid_p2;
    let slots_open = (MSG_TECH_SLOTS_FIRST..=MSG_TECH_SLOTS_LAST).contains(&w0);
    if !grid_open && !slots_open {
        return out;
    }
    let Some(vars) = SetupVars::find(src) else { return out };
    let Some(slot_i) = vars.get(src, var_id::CHOSEN_SLOT, 0).filter(|s| (0..6).contains(s)) else {
        return out;
    };
    #[allow(clippy::cast_sign_loss, clippy::cast_possible_truncation)] // in 0..6
    let slot = slot_i as u32;
    let Some(player_i) = vars.get(src, var_id::PLAYER, slot).filter(|p| (0..60).contains(p)) else {
        return out;
    };
    #[allow(clippy::cast_sign_loss, clippy::cast_possible_truncation)] // in 0..60
    let player = player_i as u32;

    let mut flags = FLAG_ACTIVE;
    if grid_open {
        flags |= FLAG_GRID_OPEN;
    }
    if slots_open {
        flags |= FLAG_SLOTS_OPEN;
    }
    let page2 = if grid_p2 {
        true
    } else if grid_p1 {
        false
    } else {
        vars.get(src, var_id::PAGE, 0).unwrap_or(0) != 0
    };
    if page2 {
        flags |= FLAG_PAGE2;
    }

    out.flags = flags;
    #[allow(clippy::cast_possible_truncation)] // slot < 6, player < 60
    {
        out.slot = slot as u8;
        out.player = player as u8;
    }
    out.edit_slot = match vars.get(src, var_id::EDIT_SLOT, 0) {
        #[allow(clippy::cast_sign_loss, clippy::cast_possible_truncation)] // in 0..5
        Some(e) if (0..EQUIPPED as i32).contains(&e) => e as u8,
        _ => 0xff,
    };
    out.page = u8::from(page2);
    #[allow(clippy::cast_sign_loss, clippy::cast_possible_truncation)] // clamped to 0..=5
    {
        out.slot_count = vars.get(src, var_id::SLOT_COUNT, player).unwrap_or(0).clamp(0, EQUIPPED as i32) as u8;
    }
    out.cursor = if grid_open { window_cursor(src, 4) } else { -1 };
    out.base_hp = clamp_i16(vars.get(src, var_id::BASE_HP, slot));
    out.current_hp = clamp_i16(vars.get(src, var_id::CURRENT_HP, slot));

    for (k, dst) in (0u32..).zip(out.key_techs.iter_mut()) {
        *dst = tech_id(vars.get(src, var_id::KEY_TECHS, player * 3 + k));
    }
    for (k, dst) in (0u32..).zip(out.equipped.iter_mut()) {
        *dst = tech_id(vars.get(src, var_id::EQUIPPED, player * 5 + k));
    }

    out.learned_p1 = vars.get(src, var_id::LEARNED_P1, player).unwrap_or(0).cast_unsigned();
    out.learned_p2 = vars.get(src, var_id::LEARNED_P2, player).unwrap_or(0).cast_unsigned();
    out.uncovered_p1 = vars.get(src, var_id::UNCOVERED_P1, slot).unwrap_or(0).cast_unsigned();
    out.uncovered_p2 = vars.get(src, var_id::UNCOVERED_P2, slot).unwrap_or(0).cast_unsigned();

    for (id, dst) in (0u32..).zip(out.tech_costs.iter_mut()) {
        *dst = clamp_i16(vars.get(src, var_id::TECH_COSTS, id));
    }
    out
}

/// Encodes `s` into the fixed 172-byte `"FXBT"` v1 wire record.
#[must_use]
pub fn encode(s: &BlitzTechMenu) -> [u8; BYTES] {
    let mut b = [0u8; BYTES];
    b[0..4].copy_from_slice(&MAGIC);
    b[4..6].copy_from_slice(&VERSION.to_le_bytes());
    #[allow(clippy::cast_possible_truncation)] // 172
    b[6..8].copy_from_slice(&(BYTES as u16).to_le_bytes());
    b[8..12].copy_from_slice(&s.update.to_le_bytes());
    b[12] = s.flags;
    b[13] = s.slot;
    b[14] = s.player;
    b[15] = s.edit_slot;
    b[16] = s.page;
    b[17] = s.slot_count;
    b[18] = s.cursor.to_le_bytes()[0];
    b[19] = 0;
    b[20..22].copy_from_slice(&s.base_hp.to_le_bytes());
    b[22..24].copy_from_slice(&s.current_hp.to_le_bytes());
    b[24..27].copy_from_slice(&s.key_techs);
    b[27..32].copy_from_slice(&s.equipped);
    b[32..36].copy_from_slice(&s.learned_p1.to_le_bytes());
    b[36..40].copy_from_slice(&s.learned_p2.to_le_bytes());
    b[40..44].copy_from_slice(&s.uncovered_p1.to_le_bytes());
    b[44..48].copy_from_slice(&s.uncovered_p2.to_le_bytes());
    for (i, &cost) in s.tech_costs.iter().enumerate() {
        let at = 48 + 2 * i;
        b[at..at + 2].copy_from_slice(&cost.to_le_bytes());
    }
    b
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_script::vm::{block, ctrl, header, var};
    use std::cell::RefCell;
    use std::collections::HashMap;

    const CTRL_WORKS: u32 = 0x0132_5ba0;
    const MSG_TABLE: u32 = 0x0186_8a90;
    const BLOCK: u32 = 0x0800_0000;
    const HEADER0: u32 = 0x0054;
    const TABLE_OFF: u32 = 0x0200;
    const ST4_OFF: u32 = 0x0002_0000;
    const ST6_OFF: u32 = 0x0001_0000;
    const SAVE: u32 = 0x0700_0000;

    #[derive(Default)]
    struct Fake(RefCell<HashMap<u32, u8>>);

    impl Fake {
        fn put(&self, at: u32, bytes: &[u8]) {
            let mut m = self.0.borrow_mut();
            for (i, b) in (0u32..).zip(bytes) {
                m.insert(at + i, *b);
            }
        }
        fn u16(&self, at: u32, v: u16) {
            self.put(at, &v.to_le_bytes());
        }
        fn u32(&self, at: u32, v: u32) {
            self.put(at, &v.to_le_bytes());
        }
        fn i32(&self, at: u32, v: i32) {
            self.put(at, &v.to_le_bytes());
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, buf: &mut [u8]) -> bool {
            let m = self.0.borrow();
            for (i, b) in (0u32..).zip(buf.iter_mut()) {
                *b = m.get(&addr.wrapping_add(i)).copied().unwrap_or(0);
            }
            true
        }
    }

    fn desc(f: &Fake, n: u32, kind: u32, storage: u32, offset: u32, len: u16) {
        let d = BLOCK + TABLE_OFF + n * var::SIZE;
        f.u32(d, (kind << 28) | (storage << 25) | offset);
        f.u16(d + var::LENGTH, len);
    }

    fn setup_fake_bltz0200() -> Fake {
        let f = Fake::default();
        f.u32(CTRL_WORKS + ctrl::BLOCK, BLOCK);
        f.u32(CTRL_WORKS + ctrl::STORAGE0, SAVE);
        f.u16(BLOCK + block::WORKERS, 7);
        f.u32(BLOCK + block::HEADERS, HEADER0);
        f.u32(BLOCK + HEADER0 + header::VARS, TABLE_OFF);
        f.u32(BLOCK + HEADER0 + header::STORAGE4, ST4_OFF);
        f.u32(BLOCK + block::STORAGE6, ST6_OFF);

        desc(&f, var_id::LEARNED_P1, var::I32, 0, 0x1000, 60);
        desc(&f, var_id::LEARNED_P2, var::I32, 0, 0x10f0, 60);
        desc(&f, var_id::EQUIPPED, var::U8, 0, 0x1266, 300);
        desc(&f, var_id::SLOT_COUNT, var::U8, 0, 0x1392, 60);
        desc(&f, var_id::BASE_HP, var::I32, 6, 0x0040, 16);
        desc(&f, var_id::CURRENT_HP, var::I32, 6, 0x0080, 16);
        desc(&f, var_id::CHOSEN_SLOT, var::I32, 6, 0x0360, 1);
        desc(&f, var_id::EDIT_SLOT, var::I32, 6, 0x0364, 1);
        desc(&f, var_id::PAGE, var::I32, 6, 0x03a8, 1);
        desc(&f, var_id::PLAYER, var::I32, 6, 0x03f4, 16);
        desc(&f, var_id::UNCOVERED_P1, var::I32, 6, 0x0434, 16);
        desc(&f, var_id::UNCOVERED_P2, var::I32, 6, 0x0474, 16);
        desc(&f, var_id::KEY_TECHS, var::I32, 4, 0x11060, 180);
        desc(&f, var_id::TECH_COSTS, var::I32, 4, 0x11514, 61);

        // Slot 2 (MF), player 14 (Brother)
        let slot: u32 = 2;
        let player: u32 = 14;
        f.i32(BLOCK + ST6_OFF + 0x0360, slot as i32);
        f.i32(BLOCK + ST6_OFF + 0x0364, 3); // editing tech slot 3 (0-based)
        f.i32(BLOCK + ST6_OFF + 0x03a8, 0); // page 1
        f.i32(BLOCK + ST6_OFF + 0x03f4 + 4 * slot, player as i32);
        f.i32(BLOCK + ST6_OFF + 0x0040 + 4 * slot, 934); // base HP
        f.i32(BLOCK + ST6_OFF + 0x0080 + 4 * slot, 884); // current HP (after passive -50)

        // Learned: Venom Shot (5), Wither Shot (11), Nap Pass 3 (19), Regen (46 -> p2 bit 16), Anti-Venom 2 (41 -> p2 bit 11)
        let lp1 = (1i32 << 5) | (1i32 << 11) | (1i32 << 19);
        let lp2 = (1i32 << 11) | (1i32 << 16);
        f.i32(SAVE + 0x1000 + 4 * player, lp1);
        f.i32(SAVE + 0x10f0 + 4 * player, lp2);
        f.i32(BLOCK + ST6_OFF + 0x0434 + 4 * slot, (1i32 << 1) | (1i32 << 5) | (1i32 << 11) | (1i32 << 19));
        f.i32(BLOCK + ST6_OFF + 0x0474 + 4 * slot, (1i32 << 11) | (1i32 << 16));

        // 4 unlocked slots: Venom Shot (5), Wither Shot (11), Regen (46), empty (0), empty (0)
        f.put(SAVE + 0x1392 + player, &[4]);
        f.put(SAVE + 0x1266 + player * 5, &[5, 11, 46, 0, 0]);

        // 3 key techs: Nap Tackle (29), Wither Tackle (32), Anti-Venom 2 (41)
        let kt_base = BLOCK + ST4_OFF + 0x11060 + player * 3 * 4;
        f.i32(kt_base, 29);
        f.i32(kt_base + 4, 32);
        f.i32(kt_base + 8, 41);

        // Costs for selected techs
        let cost_base = BLOCK + ST4_OFF + 0x11514;
        f.i32(cost_base + 5 * 4, 20);   // Venom Shot
        f.i32(cost_base + 11 * 4, 30);  // Wither Shot
        f.i32(cost_base + 19 * 4, 510); // Nap Pass 3
        f.i32(cost_base + 41 * 4, 50);  // Anti-Venom 2
        f.i32(cost_base + 46 * 4, 10);  // Regen
        f.i32(cost_base + 60 * 4, 600); // Aurochs Spirit

        // Window 4 cursor record: cursor = 18 (Nap Pass 3), first = 0, end = 32
        let rec = 0x0900_2000;
        f.u32(MSG_TABLE + 4 * 4, rec);
        f.put(rec, &[0, 0, 18, 0, 0, 32]);
        f
    }

    fn setup_blitz(win4_msg: u8, win0_msg: u8) -> BlitzState {
        let mut b = BlitzState { update: 42, flags: FLAG_SETUP, ..BlitzState::default() };
        b.window_msg[4] = win4_msg;
        b.window_msg[0] = win0_msg;
        b
    }

    #[test]
    fn reads_tech_menu_hp_key_techs_equipped_and_costs_on_page_1() {
        let f = setup_fake_bltz0200();
        let blitz = setup_blitz(MSG_TECH_GRID_P1, 30);
        let tm = read(&f, &blitz);
        assert_eq!(tm.update, 42);
        assert_eq!(tm.flags, FLAG_ACTIVE | FLAG_GRID_OPEN);
        assert_eq!(tm.slot, 2);
        assert_eq!(tm.player, 14);
        assert_eq!(tm.edit_slot, 3);
        assert_eq!(tm.page, 0);
        assert_eq!(tm.slot_count, 4);
        assert_eq!(tm.cursor, 18);
        assert_eq!(tm.base_hp, 934);
        assert_eq!(tm.current_hp, 884);
        assert_eq!(tm.key_techs, [29, 32, 41]);
        assert_eq!(tm.equipped, [5, 11, 46, 0, 0]);
        assert_eq!(tm.learned_p1, (1u32 << 5) | (1u32 << 11) | (1u32 << 19));
        assert_eq!(tm.learned_p2, (1u32 << 11) | (1u32 << 16));
        assert_eq!(tm.tech_costs[5], 20);
        assert_eq!(tm.tech_costs[19], 510);
        assert_eq!(tm.tech_costs[46], 10);
        assert_eq!(tm.tech_costs[60], 600);
    }

    #[test]
    fn page_2_message_sets_page_flag_and_page_index() {
        let f = setup_fake_bltz0200();
        let blitz = setup_blitz(MSG_TECH_GRID_P2, 30);
        let tm = read(&f, &blitz);
        assert_eq!(tm.flags, FLAG_ACTIVE | FLAG_GRID_OPEN | FLAG_PAGE2);
        assert_eq!(tm.page, 1);
    }

    #[test]
    fn inactive_outside_setup_or_when_set_techs_closed() {
        let f = setup_fake_bltz0200();
        let match_blitz = BlitzState { flags: crate::blitz::FLAG_ACTIVE, ..BlitzState::default() };
        assert_eq!(read(&f, &match_blitz).flags, 0);

        // Set Mark open (msg 37), no Set Techs window open
        let mark_blitz = setup_blitz(0xff, 37);
        assert_eq!(read(&f, &mark_blitz).flags, 0);
    }

    #[test]
    fn encodes_172_byte_wire_record() {
        let f = setup_fake_bltz0200();
        let tm = read(&f, &setup_blitz(MSG_TECH_GRID_P1, 30));
        let b = encode(&tm);
        assert_eq!(b.len(), BYTES);
        assert_eq!(&b[0..4], b"FXBT");
        assert_eq!(u16::from_le_bytes([b[4], b[5]]), VERSION);
        assert_eq!(u16::from_le_bytes([b[6], b[7]]), BYTES as u16);
        assert_eq!(u32::from_le_bytes([b[8], b[9], b[10], b[11]]), 42);
        assert_eq!(b[12], FLAG_ACTIVE | FLAG_GRID_OPEN);
        assert_eq!((b[13], b[14], b[15], b[16], b[17], b[18] as i8), (2, 14, 3, 0, 4, 18));
        assert_eq!(i16::from_le_bytes([b[20], b[21]]), 934);
        assert_eq!(i16::from_le_bytes([b[22], b[23]]), 884);
        assert_eq!(&b[24..27], &[29, 32, 41]);
        assert_eq!(&b[27..32], &[5, 11, 46, 0, 0]);
        assert_eq!(i16::from_le_bytes([b[48 + 19 * 2], b[48 + 19 * 2 + 1]]), 510);
        assert_eq!(i16::from_le_bytes([b[48 + 60 * 2], b[48 + 60 * 2 + 1]]), 600);
    }
}
