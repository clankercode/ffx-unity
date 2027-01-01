// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B611, mp-battle-api).

//! What a player who commands a monster can choose: the moves in its record and, for each, the targets it can be given.
//!
//! The game has no menu for a monster, so nothing in it lists this. The targets are worked out as its cursor does for a
//! party member's command (`TOBtlMakeTarget*Bit`), seen from the monsters' side. Only reads.

use ffx_battle::actor::bridge::{
    ms_get_chr, ms_get_chr_cursor_flag, ms_get_chr_event_flag, ms_get_chr_group, ms_get_chr_stat_death,
};
use ffx_battle::command::bridge::{ms_check_use_command, record};
use ffx_battle::state::bridge::STATUS;
use ffx_bridge::{Global, Mem};
use ffx_kernel::bridge::{COMMAND, MON_MAGIC1, MON_MAGIC2};

/// The moves in a monster's record, and the most target choices one can have: every slot alone.
pub const MOVES: usize = 16;
pub const CHOICES: usize = super::SEATS;
/// The monsters' slots.
const MONSTERS: std::ops::Range<u32> = 0x14..0x1c;
const PARTY: std::ops::Range<u32> = 0..0x12;

/// How many a move hits: `ffxu_fiend_move.scope`.
pub const SCOPE_ONE: u32 = 0;
pub const SCOPE_GROUP: u32 = 1;
pub const SCOPE_SIDE: u32 = 2;
pub const SCOPE_SELF: u32 = 3;
/// It takes no target.
pub const SCOPE_NONE: u32 = 4;

/// `ffxu_fiend_move` in `native/include/ffx_unity_core.h`.
#[repr(C)]
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Move {
    pub id: u32,
    /// What the record says; a monster pays none.
    pub mp: u32,
    /// 1: it can be used now, and has a choice.
    pub usable: u32,
    pub scope: u32,
    pub choices: u32,
    /// The first `choices`: a bit for each slot the move would hit.
    pub targets: [u32; CHOICES],
}

/// The moves of the monster in slot `actor`, in its record's order; `None` when no such monster fights.
pub fn moves(mem: &mut impl Mem, actor: u32) -> Option<Vec<Move>> {
    if STATUS.get(mem) == 0 || !MONSTERS.contains(&actor) {
        return None;
    }
    let a = ms_get_chr(mem, actor);
    let on = |mem: &_, o: u32| byte(mem, a, o) != 0;
    // there, in the fight, and neither gone nor down
    if !on(mem, 0x10) || !on(mem, 0xdc8) || on(mem, 0xdcd) || on(mem, 0xdcc) {
        return None;
    }
    let data: u32 = mem.read(a.wrapping_add(0xf80));
    if data == 0 {
        return None;
    }
    let mut all: Vec<Move> = Vec::with_capacity(MOVES);
    for k in 0..MOVES as u32 {
        let id = mem.read::<u16>(data.wrapping_add(0x50 + 2 * k));
        if all.iter().all(|m| m.id != u32::from(id))
            && let Some(m) = read(mem, actor, id)
        {
            all.push(m);
        }
    }
    Some(all)
}

fn byte(mem: &impl Mem, at: u32, o: u32) -> u8 {
    mem.read(at.wrapping_add(o))
}

fn read(mem: &mut impl Mem, actor: u32, id: u16) -> Option<Move> {
    let table: Global<u32> = match id >> 12 {
        3 => COMMAND,
        4 => MON_MAGIC1,
        6 => MON_MAGIC2,
        _ => return None,
    };
    // past the table's end the game's own lookup gives its first record
    let at = table.get(mem);
    let there = at != 0
        && (0..u32::from(mem.read::<u16>(at))).any(|k| {
            let d = at.wrapping_add(8 + 12 * k);
            (mem.read::<u16>(d)..=mem.read::<u16>(d + 2)).contains(&(id & 0xfff))
        });
    if !there {
        return None;
    }
    let r = record(mem, id.into());
    // one that opens a window is no move
    if matches!(byte(mem, r, 0x16) & 0xf8, 8 | 0x10) {
        return None;
    }
    let flags: u16 = mem.read(r.wrapping_add(0x1a));
    let scope = match (flags & 1, flags >> 2 & 3) {
        (0, _) => SCOPE_NONE,
        (_, 0) => SCOPE_ONE,
        (_, 1) => SCOPE_GROUP,
        (_, 2) => SCOPE_SIDE,
        _ => SCOPE_SELF,
    };
    let mut m = Move { id: id.into(), mp: byte(mem, r, 0x25).into(), scope, ..Move::default() };
    for targets in choices(mem, actor, id, flags, scope) {
        m.targets[m.choices as usize] = targets;
        m.choices += 1;
    }
    m.usable = u32::from(m.choices > 0 && ms_check_use_command(mem, actor, r, 0) >= 0);
    Some(m)
}

fn choices(mem: &impl Mem, actor: u32, id: u16, flags: u16, scope: u32) -> Vec<u32> {
    match scope {
        SCOPE_NONE => return vec![0],
        SCOPE_SELF => return vec![1 << actor],
        _ => {}
    }
    // bit 1: the other side; bit 5: either
    let sides = if flags & 2 != 0 { [PARTY, MONSTERS] } else { [MONSTERS, PARTY] };
    let mut all = Vec::new();
    for side in sides.into_iter().take(if flags & 0x20 != 0 { 2 } else { 1 }) {
        let there: Vec<u32> = side.filter(|&i| reached(mem, i, id, flags)).collect();
        let bits = |on: &dyn Fn(u32) -> bool| there.iter().filter(|&&i| on(i)).fold(0u32, |m, &i| m | 1 << i);
        match scope {
            SCOPE_ONE => all.extend(there.iter().map(|&i| 1u32 << i)),
            SCOPE_GROUP => all.extend((0..8).map(|g| bits(&|i| ms_get_chr_group(mem, i) == g)).filter(|&m| m != 0)),
            _ => all.extend(Some(bits(&|_| true)).filter(|&m| m != 0)),
        }
    }
    all
}

/// Whether the cursor can stand on slot `i` for a command with these target flags.
fn reached(mem: &impl Mem, i: u32, id: u16, flags: u16) -> bool {
    let a = ms_get_chr(mem, i);
    let on = |o: u32| byte(mem, a, o) != 0;
    let event = match ms_get_chr_event_flag(mem, i, id.into()) {
        0 => flags & 0x400 != 0,
        1 => flags & 0x800 != 0,
        _ => false,
    };
    on(0x10)
        && !on(0xdcd)
        && (on(0xdc8) || on(0xdca))
        && event
        && ms_get_chr_cursor_flag(mem, i) == 1
        && (flags & 0x40 != 0 || ms_get_chr_stat_death(mem, i) == 0)
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_battle::actor::bridge::CHR_TOP;
    use ffx_host::exec::Exec;

    const ACTOR: u32 = 0xf90;
    /// A record's size in the test's tables.
    const RECORD: u32 = 0x5c;
    /// Reaches who fights and who is under an event; the flags of a move on one of the other side.
    const FOE: u16 = 0xc00 | 1 | 2;

    struct Field(Exec, u32);

    impl Field {
        /// Tidus (0), Yuna (1), Auron (2, down), and three monsters: 0x14 and 0x15 in group 1, 0x16 in group 2.
        fn new() -> Self {
            let e = super::super::tests::game();
            let base = e.shared().arena().map_anywhere(0x0300_0000, 0x4_0000, "fiend").expect("memory");
            let f = Self(e, base);
            let mut mem = f.0.mem();
            STATUS.set(&mut mem, 1);
            CHR_TOP.set(&mut mem, base);
            for (i, group) in [(0u32, 0u8), (1, 0), (2, 0), (0x14, 1), (0x15, 1), (0x16, 2)] {
                f.put(i, 0x10, 1);
                f.put(i, 0xdc8, 1);
                f.put(i, 0xdd9, 1);
                f.put(i, 0x504, group);
            }
            f.put(2, 0xdcc, 1);
            mem.write(f.actor(0x14) + 0xf80, base + 0x2_0000);
            for (t, table) in (0u32..).zip([COMMAND, MON_MAGIC1, MON_MAGIC2]) {
                let at = base + 0x2_1000 + 0x1000 * t;
                table.set(&mut mem, at);
                mem.write(at, 1u16);
                for (o, v) in [(8, 0u16), (10, 7), (12, RECORD as u16), (14, 8 * RECORD as u16)] {
                    mem.write(at + o, v);
                }
                mem.write(at + 16, 20u32);
            }
            f
        }

        fn actor(&self, i: u32) -> u32 {
            self.1 + ACTOR * i
        }

        fn put(&self, i: u32, o: u32, v: u8) {
            self.0.mem().write(self.actor(i) + o, v);
        }

        /// The monster 0x14 has these moves, each with its target flags.
        fn knows(&self, moves: &[(u16, u16)]) {
            let mut mem = self.0.mem();
            for k in 0..16u32 {
                let (id, flags) = moves.get(k as usize).copied().unwrap_or((0, 0));
                mem.write(self.1 + 0x2_0050 + 2 * k, id);
                let table = match id >> 12 {
                    3 => 0,
                    4 => 1,
                    6 => 2,
                    _ => continue,
                };
                let r = self.1 + 0x2_1000 + 0x1000 * table + 20 + RECORD * u32::from(id & 7);
                mem.write(r + 0x1a, flags);
                mem.write(r + 0x25, 9u8);
            }
        }

        fn moves(&self) -> Option<Vec<Move>> {
            moves(&mut self.0.mem(), 0x14)
        }

        fn targets(&self, flags: u16) -> (u32, Vec<u32>) {
            self.knows(&[(0x4001, flags)]);
            let m = self.moves().expect("a monster")[0];
            (m.scope, m.targets[..m.choices as usize].to_vec())
        }
    }

    #[test]
    fn a_monsters_moves_are_its_records() {
        let _one = super::super::tests::fresh();
        let f = Field::new();
        // twice the same, none, an item, past the table's end
        f.knows(&[(0x4001, FOE), (0x6002, FOE), (0x4001, FOE), (0, 0), (0x3003, FOE), (0x2001, FOE), (0x4008, FOE)]);
        let all = f.moves().expect("a monster");
        assert_eq!(all.iter().map(|m| (m.id, m.mp, m.usable)).collect::<Vec<_>>(), [(0x4001, 9, 1), (0x6002, 9, 1), (0x3003, 9, 1)]);
        // a command that opens a window is none
        f.0.mem().write(f.1 + 0x2_1000 + 20 + RECORD * 3 + 0x16, 8u8);
        assert_eq!(f.moves().map(|m| m.len()), Some(2));
    }

    #[test]
    fn the_targets_are_the_cursors() {
        let _one = super::super::tests::fresh();
        let f = Field::new();
        assert_eq!(f.targets(FOE), (SCOPE_ONE, vec![1, 2]), "who is down cannot be hit");
        assert_eq!(f.targets(FOE | 0x40), (SCOPE_ONE, vec![1, 2, 4]), "but raised");
        assert_eq!(f.targets(FOE & !2), (SCOPE_ONE, vec![1 << 0x14, 1 << 0x15, 1 << 0x16]), "its own side");
        assert_eq!(f.targets(FOE | 0x20), (SCOPE_ONE, vec![1, 2, 1 << 0x14, 1 << 0x15, 1 << 0x16]), "either");
        assert_eq!(f.targets(FOE | 4), (SCOPE_GROUP, vec![3]));
        assert_eq!(f.targets(FOE & !2 | 4), (SCOPE_GROUP, vec![3 << 0x14, 1 << 0x16]));
        assert_eq!(f.targets(FOE & !2 | 8), (SCOPE_SIDE, vec![7 << 0x14]));
        assert_eq!(f.targets(FOE | 0xc), (SCOPE_SELF, vec![1 << 0x14]));
        assert_eq!(f.targets(0), (SCOPE_NONE, vec![0]));
        assert_eq!(f.targets(3), (SCOPE_ONE, vec![]), "nobody the move reaches");
        assert_eq!(f.moves().unwrap()[0].usable, 0);
        // gone, not there, no cursor on it, waiting on an event of its own
        for (o, v) in [(0xdcd, 1u8), (0x10, 0), (0xdc8, 0), (0xdd9, 0), (0xddd, 1)] {
            let f = Field::new();
            f.put(0, o, v);
            f.put(0, 0xdde, 5);
            assert_eq!(f.targets(FOE), (SCOPE_ONE, vec![2]), "{o:#x}");
        }
    }

    /// Every choice offered is one the check of a peer's command lets through. Besides them only what the other games' own fiend
    /// menus give instead (`allow::offhand`): one of a group, and the monster itself for a move without targets.
    #[test]
    fn what_is_offered_is_what_may_be_commanded() {
        let _one = super::super::tests::fresh();
        let own = 1u32 << 0x14;
        let cases: [(u16, &[u32]); 11] = [
            (FOE, &[]),
            (FOE | 0x40, &[]),
            (FOE & !2, &[]),
            (FOE | 0x20, &[]),
            (FOE | 4, &[1, 2]),
            (FOE & !2 | 4, &[own, 1 << 0x15]),
            (FOE | 8, &[]),
            (FOE & !2 | 8, &[]),
            (FOE | 0x28, &[]),
            (FOE | 0xc, &[]),
            (0, &[own]),
        ];
        for (flags, others) in cases {
            let f = Field::new();
            for i in [0, 1, 2, 0x14, 0x15, 0x16] {
                f.put(i, 0xdd2, 1);
            }
            f.knows(&[(0x4001, flags)]);
            let m = f.moves().expect("a monster")[0];
            assert_eq!(m.usable, 1);
            let offered = &m.targets[..m.choices as usize];
            for targets in (0..32).map(|i| 1u32 << i).chain([0, 3, 7, 3 << 0x14, 7 << 0x14, u32::MAX]).chain(offered.iter().copied()) {
                let mut block = [0u8; super::super::COMMAND_BLOCK];
                (block[0], block[3], block[8], block[9]) = (0x14, 1, 0x01, 0x40);
                block[16..20].copy_from_slice(&targets.to_le_bytes());
                let may = super::super::allow::check(&mut f.0.mem(), &block, 0);
                let good = offered.contains(&targets) || others.contains(&targets);
                assert_eq!(may.is_ok(), good, "flags {flags:#x} targets {targets:#x}: {may:?}");
            }
        }
    }

    #[test]
    fn only_a_monster_that_fights_has_moves() {
        let _one = super::super::tests::fresh();
        let f = Field::new();
        f.knows(&[(0x4001, FOE)]);
        let mut mem = f.0.mem();
        for actor in [0, 1, 0x13, 0x1c, 0x1f, 0xff, u32::MAX] {
            assert_eq!(moves(&mut mem, actor), None, "{actor:#x}");
        }
        assert_eq!(moves(&mut mem, 0x17), None, "nobody there");
        assert_eq!(moves(&mut mem, 0x15), None, "without a record");
        assert_eq!(f.moves().map(|m| m.len()), Some(1));
        for o in [0xdcc, 0xdcd] {
            f.put(0x14, o, 1);
            assert_eq!(f.moves(), None, "{o:#x}");
            f.put(0x14, o, 0);
        }
        STATUS.set(&mut mem, 0);
        assert_eq!(f.moves(), None, "no battle");
    }
}
