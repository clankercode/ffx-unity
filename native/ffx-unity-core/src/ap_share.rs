// SPDX-License-Identifier: MIT OR Apache-2.0

//! Optional AP share: at the end of a battle, marks every eligible party member
//! as having participated so they receive battle AP automatically without having
//! to be swapped in and take an action.
//!
//! Disabled by default (`AP_SHARE == false`). While disabled, the hook exits
//! after one atomic load with zero guest memory reads or writes.
//!
//! ## How FFX distributes battle AP
//!
//! 1. At battle start (`MsSetRamChrData` -> `party_defaults`), every currently
//!    joined party member (`ply_save + 0x2c` bit 0, plus the active battle
//!    party) has its battle actor marked present (`actor + 0x10 = 1`).
//! 2. When a monster dies, `MsGetItem` calls `MsApUp` for all 18 character
//!    slots, accumulating base AP into `g_TkBtlEndResults` (`0x0231_0f20`,
//!    `AP[i]`) for every character that has not escaped (`+0xdcd == 0`) and
//!    does not wear No AP (`+0x6be & 0x40 == 0`). Active alive characters also
//!    receive their Double/Triple AP and Gillionaire multipliers in `MsApUp`.
//! 3. When a character (`0..8`) performs a qualifying battle action, FFX sets
//!    `g_BtlTookPart[i] = 1` (`0x0231_0ec4`). Active / swapped-in characters
//!    also have `g_BtlCountsBattle[i] = 1` (`0x0231_0ea0`).
//! 4. At battle end, `MsBtlGetTerm` (`0x0079_8b70`) resets `AP[i]` back to
//!    `START_AP[i]` (`0x0231_0ed8`) for anyone with `TOOK_PART[i] == 0` or
//!    KO'd (`+0xdcc != 0`) or Petrified (`+0xdce != 0`), and increments battle
//!    counts for `COUNTS_BATTLE[i] != 0`.
//! 5. `BtlEnd_BuildList` (`0x008b_de00`) builds the results screen rows from
//!    `COUNTS_BATTLE[0..8]` and pays out `AP[i]` via `BtlEnd_CountApSteps` ->
//!    `MsSaveAddAP`.
//!
//! By chaining a pre-hook onto `MsBtlGetTerm`, AP share sets `TOOK_PART[i] = 1`
//! and `COUNTS_BATTLE[i] = 1` for every present (`+0x10 != 0`), non-KO'd
//! (`+0xdcc == 0`), non-petrified (`+0xdce == 0`) party member (`0..8`) who
//! accumulated AP (`AP[i] > START_AP[i]`), skipping Game Over (`END_KIND == 1`)
//! and Soft Reset (`END_KIND == 6`). The game's own `MsBtlGetTerm`, results
//! screen, S.Lv cap, and `MsSaveAddAP` pipeline then run identically to every
//! party member having participated.

use std::sync::Arc;
use std::sync::atomic::{AtomicBool, Ordering};

use ffx_battle::actor::ACTOR_SIZE;
use ffx_battle::actor::bridge::{CHR_TOP, ms_get_chr};
use ffx_battle::battle_end::bridge::END_KIND;
use ffx_battle::flow::bridge::{COUNTS_BATTLE, TOOK_PART};
use ffx_battle::misc::bridge::START_AP;
use ffx_battle::turn::bridge::AP;
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `MsBtlGetTerm()` (`0x0079_8b70`, cdecl).
pub const MS_BTL_GET_TERM: u32 = 0x0079_8b70;

/// Party character slots that can earn AP (`0..7` permanent party, `7` guest Seymour; never aeons `8..18`).
const PARTY_SLOTS: u32 = 8;
/// Actor byte: present in this battle's party (active or joined reserve).
const OFF_PRESENT: u32 = 0x10;
/// Actor byte: KO'd (`MsBtlGetTerm` clears AP when nonzero).
const OFF_KO: u32 = 0xdcc;
/// Actor byte: Petrified (`MsBtlGetTerm` clears AP when nonzero).
const OFF_STONE: u32 = 0xdce;

/// Battle end kinds where AP share must not run: 1 = Game Over, 6 = Soft Reset.
const END_KIND_GAME_OVER: i8 = 1;
const END_KIND_SOFT_RESET: i8 = 6;

static ENABLED: AtomicBool = AtomicBool::new(false);

/// Enables or disables AP share (disabled by default).
pub fn set_enabled(on: bool) {
    ENABLED.store(on, Ordering::Release);
}

/// Whether AP share is currently enabled.
#[must_use]
pub fn enabled() -> bool {
    ENABLED.load(Ordering::Acquire)
}

/// Chains the `MsBtlGetTerm` pre-hook before boot (keeps the current setting,
/// which may have been pushed before `Game::start`).
pub fn register(table: &mut Table) {
    assert!(
        table.chain(MS_BTL_GET_TERM, Link::Rust(on_btl_get_term)),
        "missing MsBtlGetTerm port {MS_BTL_GET_TERM:#x}"
    );
}

fn can_apply(arena: &Arena, mem: &impl Mem) -> bool {
    let required = [
        (END_KIND.ptr(mem).addr, 1usize),
        (CHR_TOP.ptr(mem).addr, 4),
        (COUNTS_BATTLE.ptr(mem).addr, 18),
        (TOOK_PART.ptr(mem).addr, 18),
        (START_AP.ptr(mem).addr, 18 * 4),
        (AP.ptr(mem).addr, 18 * 4),
    ];
    if !required.iter().all(|&(addr, len)| arena.is_mapped(addr, len)) {
        return false;
    }
    let top = CHR_TOP.get(mem);
    top != 0 && arena.is_mapped(top, (PARTY_SLOTS * ACTOR_SIZE) as usize)
}

/// Marks every eligible party member (`0..8`) in `TOOK_PART` and `COUNTS_BATTLE`
/// right before `MsBtlGetTerm` runs. Returns a bitmask of slots that were
/// marked (bit `i` set when slot `i` qualified).
pub(crate) fn apply_before_btl_get_term(mem: &mut impl Mem) -> u8 {
    let kind = END_KIND.get(mem);
    if kind == END_KIND_GAME_OVER || kind == END_KIND_SOFT_RESET {
        return 0;
    }
    if CHR_TOP.get(mem) == 0 {
        return 0;
    }
    let counts = COUNTS_BATTLE.ptr(mem).addr;
    let took = TOOK_PART.ptr(mem).addr;
    let start_ap = START_AP.ptr(mem).addr;
    let ap = AP.ptr(mem).addr;
    let mut marked = 0u8;
    for i in 0..PARTY_SLOTS {
        let a = ms_get_chr(mem, i);
        if a == 0 {
            continue;
        }
        let present = mem.read::<u8>(a.wrapping_add(OFF_PRESENT)) != 0;
        let ko = mem.read::<u8>(a.wrapping_add(OFF_KO)) != 0;
        let stone = mem.read::<u8>(a.wrapping_add(OFF_STONE)) != 0;
        let gained = mem.read::<u32>(ap.wrapping_add(4 * i));
        let initial = mem.read::<u32>(start_ap.wrapping_add(4 * i));
        if present && !ko && !stone && gained > initial {
            mem.write(took.wrapping_add(i), 1u8);
            mem.write(counts.wrapping_add(i), 1u8);
            marked |= 1u8 << i;
        }
    }
    marked
}

fn on_btl_get_term(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if enabled() && e.is_main() {
        let arena = Arc::clone(e.arena());
        let mut mem = e.mem();
        if can_apply(&arena, &mem) {
            apply_before_btl_get_term(&mut mem);
        }
    }
    next.call(e, args)
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_battle::flow::bridge::ms_btl_get_term;
    use ffx_battle::save::bridge::PLY_SAVE;
    use ffx_host::table::Port;
    use std::collections::HashMap;

    const TEST_CHR_TOP: u32 = 0x2000_0000;

    #[derive(Default)]
    struct FakeMem {
        bytes: HashMap<u32, u8>,
    }

    impl FakeMem {
        fn actor(&mut self, i: u32) -> u32 {
            TEST_CHR_TOP + i * ACTOR_SIZE
        }

        fn setup_battle(&mut self, end_kind: i8) {
            END_KIND.set(self, end_kind);
            CHR_TOP.set(self, TEST_CHR_TOP);
        }

        #[allow(clippy::too_many_arguments)]
        fn set_member(
            &mut self,
            i: u32,
            present: bool,
            counts: bool,
            took_part: bool,
            ko: bool,
            stone: bool,
            start_ap: u32,
            ap: u32,
        ) {
            let a = self.actor(i);
            self.write(a + OFF_PRESENT, u8::from(present));
            self.write(a + OFF_KO, u8::from(ko));
            self.write(a + OFF_STONE, u8::from(stone));
            let c_addr = COUNTS_BATTLE.ptr(self).addr + i;
            let t_addr = TOOK_PART.ptr(self).addr + i;
            let s_addr = START_AP.ptr(self).addr + 4 * i;
            let a_addr = AP.ptr(self).addr + 4 * i;
            self.write(c_addr, u8::from(counts));
            self.write(t_addr, u8::from(took_part));
            self.write(s_addr, start_ap);
            self.write(a_addr, ap);
        }

        fn ap_of(&self, i: u32) -> u32 {
            let a_addr = AP.ptr(self).addr + 4 * i;
            self.read(a_addr)
        }

        fn counts_of(&self, i: u32) -> u8 {
            let c_addr = COUNTS_BATTLE.ptr(self).addr + i;
            self.read(c_addr)
        }

        fn battles_of(&self, i: u32) -> i32 {
            let at = PLY_SAVE.ptr(self).addr + i * 0x94 + 0x50;
            self.read(at)
        }
    }

    impl Mem for FakeMem {
        fn image_base(&self) -> u32 {
            ffx_bridge::IMAGE_BASE
        }

        fn read_bytes(&self, addr: u32, out: &mut [u8]) {
            for (k, slot) in out.iter_mut().enumerate() {
                *slot = self.bytes.get(&addr.wrapping_add(k as u32)).copied().unwrap_or(0);
            }
        }

        fn write_bytes(&mut self, addr: u32, src: &[u8]) {
            for (k, &b) in src.iter().enumerate() {
                self.bytes.insert(addr.wrapping_add(k as u32), b);
            }
        }
    }

    #[test]
    fn hook_chains_onto_ported_ms_btl_get_term() {
        let mut table = ffx_host::ports::table();
        assert!(
            table.get(MS_BTL_GET_TERM).is_some(),
            "MsBtlGetTerm {MS_BTL_GET_TERM:#x} must exist in ffx-host ports table"
        );
        register(&mut table);
        let entry = table.get(MS_BTL_GET_TERM).expect("chained entry");
        assert!(
            matches!(entry.port, Port::Chain(_)),
            "MsBtlGetTerm must be a hook chain after register"
        );
    }

    #[test]
    fn shares_ap_with_active_non_acting_and_joined_reserve_only() {
        let mut m = FakeMem::default();
        m.setup_battle(2); // normal victory
        // 0 Tidus: active, acted (Double AP -> 200)
        m.set_member(0, true, true, true, false, false, 0, 200);
        // 1 Yuna: active, did NOT get a turn before Tidus one-shot fiend (100 AP)
        m.set_member(1, true, true, false, false, false, 0, 100);
        // 2 Auron: NOT joined yet (present=false), MsApUp still wrote 100
        m.set_member(2, false, false, false, false, false, 0, 100);
        // 3 Kimahri: joined reserve (present=true, counts=false, took_part=false)
        m.set_member(3, true, false, false, false, false, 0, 100);
        // 4 Wakka: active, KO'd at battle end
        m.set_member(4, true, true, true, true, false, 0, 100);
        // 5 Lulu: joined reserve, petrified
        m.set_member(5, true, false, false, false, true, 0, 100);
        // 6 Rikku: joined reserve wearing No AP (MsApUp gave 0)
        m.set_member(6, true, false, false, false, false, 0, 0);
        // 7 Seymour: not in party
        m.set_member(7, false, false, false, false, false, 0, 100);
        // 8 Valefor (aeon): present, must never be touched
        m.set_member(8, true, false, false, false, false, 0, 100);

        let marked = apply_before_btl_get_term(&mut m);
        assert_eq!(marked, (1 << 0) | (1 << 1) | (1 << 3));

        ms_btl_get_term(&mut m);

        assert_eq!(m.ap_of(0), 200, "Tidus keeps Double AP");
        assert_eq!(m.ap_of(1), 100, "Yuna (active, no turn) keeps AP");
        assert_eq!(m.ap_of(2), 0, "unjoined Auron gets 0 AP");
        assert_eq!(m.counts_of(2), 0, "unjoined Auron not added to results list");
        assert_eq!(m.ap_of(3), 100, "reserve Kimahri gets full battle AP");
        assert_eq!(m.counts_of(3), 1, "reserve Kimahri appears on results screen");
        assert_eq!(m.battles_of(3), 1, "reserve Kimahri counts the battle");
        assert_eq!(m.ap_of(4), 0, "KO'd Wakka gets 0 AP");
        assert_eq!(m.ap_of(5), 0, "petrified Lulu gets 0 AP");
        assert_eq!(m.counts_of(5), 0, "petrified reserve Lulu not added to results list");
        assert_eq!(m.ap_of(6), 0, "No-AP reserve Rikku gets 0 AP");
        assert_eq!(m.counts_of(6), 0, "No-AP reserve Rikku not needlessly added");
        assert_eq!(m.ap_of(7), 0, "absent Seymour gets 0 AP");
        assert_eq!(m.ap_of(8), 0, "aeon Valefor never gets AP");
        assert_eq!(m.counts_of(8), 0, "aeon Valefor never added to counts");
    }

    #[test]
    fn skips_game_over_and_soft_reset() {
        for kind in [END_KIND_GAME_OVER, END_KIND_SOFT_RESET] {
            let mut m = FakeMem::default();
            m.setup_battle(kind);
            m.set_member(0, true, true, false, false, false, 0, 150);
            m.set_member(3, true, false, false, false, false, 0, 150);

            assert_eq!(apply_before_btl_get_term(&mut m), 0);
            assert_eq!(m.counts_of(3), 0);
            ms_btl_get_term(&mut m);
            assert_eq!(m.ap_of(0), 0);
            assert_eq!(m.ap_of(3), 0);
        }
    }

    #[test]
    fn handles_flee_after_kill_empty_flee_overdrive_to_ap_and_multiwave() {
        // Empty flee (0 AP gained): nothing marked.
        let mut empty = FakeMem::default();
        empty.setup_battle(3); // escape
        empty.set_member(0, true, true, true, false, false, 0, 0);
        empty.set_member(1, true, false, false, false, false, 0, 0);
        assert_eq!(apply_before_btl_get_term(&mut empty), 0);
        assert_eq!(empty.counts_of(1), 0);

        // Overdrive->AP + flee: only character with AP > start_ap is marked; reserve with 0 stays untouched.
        let mut od = FakeMem::default();
        od.setup_battle(3);
        od.set_member(0, true, true, false, false, false, 0, 50_000);
        od.set_member(1, true, false, false, false, false, 0, 0);
        assert_eq!(apply_before_btl_get_term(&mut od), 1 << 0);
        assert_eq!(od.counts_of(1), 0);
        ms_btl_get_term(&mut od);
        assert_eq!(od.ap_of(0), 50_000);
        assert_eq!(od.ap_of(1), 0);

        // Multi-wave battle: wave 1 left START_AP=80, wave 2 added 120 -> AP=200.
        let mut wave = FakeMem::default();
        wave.setup_battle(2);
        wave.set_member(3, true, false, false, false, false, 80, 200);
        wave.set_member(5, true, true, false, true, false, 80, 200); // KO'd in wave 2
        assert_eq!(apply_before_btl_get_term(&mut wave), 1 << 3);
        ms_btl_get_term(&mut wave);
        assert_eq!(wave.ap_of(3), 200, "reserve keeps wave 1 + wave 2 AP");
        assert_eq!(wave.ap_of(5), 80, "KO'd member reverts to wave 1 START_AP");
    }

    #[test]
    fn includes_seymour_only_when_present_and_handles_null_chr_top() {
        let mut m = FakeMem::default();
        m.setup_battle(2);
        m.set_member(7, true, false, false, false, false, 0, 250);
        assert_eq!(apply_before_btl_get_term(&mut m), 1 << 7);
        ms_btl_get_term(&mut m);
        assert_eq!(m.ap_of(7), 250);
        assert_eq!(m.counts_of(7), 1);

        let mut null_top = FakeMem::default();
        END_KIND.set(&mut null_top, 2);
        CHR_TOP.set(&mut null_top, 0);
        assert_eq!(apply_before_btl_get_term(&mut null_top), 0);
    }
}
