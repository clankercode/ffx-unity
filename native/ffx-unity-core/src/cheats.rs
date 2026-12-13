// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B290, mod-actions): vetted game-changing actions for mods and the Esc menu, applied on the game thread.

//! Grant AP (`ffxu_grant_ap`).
//!
//! AP earned in battle reach a character's save record through the results screen's count-up
//! (`BtlEnd_CountApStep_008ba4e0` → `BtlEnd_AddAP_008bdaf0` → `MsSaveAddAP_00784610`):
//!
//! - at sphere level 99 or more (`ply_save +0x3b`) the AP still to pay are dropped;
//! - a step that reaches the next level at sphere level 98 is cut to what is missing (the character lands on 99 with
//!   no AP over), and the rest of the count is then dropped by the rule above;
//! - otherwise the step is added by `MsSaveAddAP`, which adds it to total and current AP (`+0x14`, `+0x18`, each
//!   kept within 0..=999,999,999) and pays levels while current AP reach `MsGetNextAP` and the level is below 99.
//!
//! The count-up's step size (`BtlEnd_ApStep`, about 1/189 of a level) only decides which step crosses from 98 to
//! 99; with the cut and the drop that follow it, the outcome is the same as adding the AP one level at a time, which
//! is what [`grant`] does: at most one `MsSaveAddAP` call per sphere level gained, plus one for the remainder. The
//! adds go through the game's own `MsSaveAddAP` on its main thread at the frame boundary
//! (`crate::game::run_frame_jobs`), after a gate read there ([`gate`]): never in battle (its results pay AP the
//! same way), with a Triangle menu or the sphere grid open, or while a room change is under way.

use std::collections::VecDeque;
use std::sync::{Mutex, PoisonError};

use ffx_bridge::Mem;
use serde_json::json;

use crate::battle::Source;

/// `MsSaveAddAP_00784610(chr, n)` (cdecl): the routine the battle results pay AP through.
pub const MS_SAVE_ADD_AP: u32 = 0x0078_4610;
/// `g_SaveData`'s `ply_save` array (stride `0x94`).
const PLY_SAVE: u32 = 0x0113_205c;
const PLY_SAVE_SIZE: u32 = 0x94;
const PLY_TOTAL_AP: u32 = 0x14;
const PLY_AP: u32 = 0x18;
const PLY_FLAGS: u32 = 0x2c;
const PLY_SPHERE_LEVEL: u32 = 0x3b;
/// The party members AP can go to: Tidus .. Rikku (`0..=6`). Seymour (7) is a guest and the aeons earn no AP.
pub const MEMBERS: u32 = 7;
/// The most one request may grant a member (the game keeps AP within 999,999,999).
pub const MAX_AMOUNT: u32 = 99_999_999;
/// The amount that asks for "enough for the next sphere level" (each member's own `MsGetNextAP` less its AP).
pub const NEXT_LEVEL: u32 = 0;
/// The sphere level past which battle AP are dropped.
const LEVEL_CAP: u8 = 99;

/// `g_SphereGrid` running (`g_AbmapRunning`, 1 while the sphere grid screen runs).
const SPHERE_GRID_RUNNING: u32 = 0x01a8_5f70;
/// `g_SaveMachineState` (1..=6 a save being written, 0x15..=0x1b the Al Bhed merge) and `g_SaveScreenState` /
/// `g_SaveScreenIsSave` (the game's save screen open): the same reads as load anywhere's refusal (`abi::saves`).
const SAVE_MACHINE_STATE: u32 = 0x00ce_72e8;
const SAVE_SCREEN_STATE: u32 = 0x00cc_b994;
const SAVE_SCREEN_IS_SAVE: u32 = 0x00cc_b99c;

/// What one member's grant did.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct Grant {
    pub chr: u32,
    pub asked: u32,
    /// AP added to the save (total AP grew by this).
    pub added: u32,
    /// AP dropped at sphere level 99, as the battle results drop them.
    pub dropped: u32,
    pub level_before: u8,
    pub level_after: u8,
    pub ap_before: u32,
    pub ap_after: u32,
}

/// The save record `grant` works on: reads, and the game's `MsSaveAddAP`.
pub trait ApSave {
    fn level(&mut self, chr: u32) -> u8;
    fn ap(&mut self, chr: u32) -> u32;
    fn total(&mut self, chr: u32) -> u32;
    /// `MsGetNextAP(chr)`: the AP the next sphere level costs.
    fn next(&mut self, chr: u32) -> i32;
    /// `MsSaveAddAP(chr, n)`.
    fn add(&mut self, chr: u32, n: u32) -> Result<(), String>;
}

/// `amount` AP to `chr` as the battle results would pay them (see the module's notes).
pub fn grant(save: &mut impl ApSave, chr: u32, amount: u32) -> Result<Grant, String> {
    let mut g = Grant {
        chr,
        asked: amount,
        level_before: save.level(chr),
        ap_before: save.ap(chr),
        ..Grant::default()
    };
    let total_before = save.total(chr);
    let mut rest = amount;
    // at most one pass per level (99), the cut at 98 and the remainder; the bound only guards against a broken table
    for _ in 0..=u32::from(LEVEL_CAP) + 2 {
        if rest == 0 {
            break;
        }
        let level = save.level(chr);
        if level >= LEVEL_CAP {
            break;
        }
        let next = save.next(chr);
        if next <= 0 {
            // MsSaveAddAP adds and pays no level for a table without a cost: the results do the same
            save.add(chr, rest)?;
            rest = 0;
            break;
        }
        // BtlEnd_CountApStep pays at most what the next level is missing per step, so each MsSaveAddAP call pays one
        // level at most; BtlEnd_AddAP's cut at 98 (the step that reaches 99 is what is missing) is this same rule, and
        // what is left once S.Lv 99 is reached is dropped below
        let missing = next.cast_unsigned().saturating_sub(save.ap(chr));
        let step = rest.min(missing.max(1));
        save.add(chr, step)?;
        rest -= step;
    }
    g.dropped = rest;
    g.level_after = save.level(chr);
    g.ap_after = save.ap(chr);
    g.added = save.total(chr).wrapping_sub(total_before);
    Ok(g)
}

/// Enough AP for `chr`'s next sphere level (what [`NEXT_LEVEL`] asks for), paid as [`grant`] pays them.
pub fn grant_next(save: &mut impl ApSave, chr: u32) -> Result<Grant, String> {
    if save.level(chr) >= LEVEL_CAP {
        return Err(format!("already at S.Lv {LEVEL_CAP}"));
    }
    let next = save.next(chr);
    if next <= 0 {
        return Err("no next sphere level in the kernel table".into());
    }
    let missing = next.cast_unsigned().saturating_sub(save.ap(chr)).max(1);
    grant(save, chr, missing)
}

/// A save record in plain memory, `MsSaveAddAP` and `MsGetNextAP` as ffx-rust ports them (the tests' stand-in for
/// the game's own code).
#[cfg(test)]
pub struct MemSave<M: Mem>(pub M);

fn ply(chr: u32) -> u32 {
    PLY_SAVE + PLY_SAVE_SIZE * chr
}

#[cfg(test)]
impl<M: Mem> ApSave for MemSave<M> {
    fn level(&mut self, chr: u32) -> u8 {
        self.0.read(ply(chr) + PLY_SPHERE_LEVEL)
    }
    fn ap(&mut self, chr: u32) -> u32 {
        self.0.read(ply(chr) + PLY_AP)
    }
    fn total(&mut self, chr: u32) -> u32 {
        self.0.read(ply(chr) + PLY_TOTAL_AP)
    }
    fn next(&mut self, chr: u32) -> i32 {
        ffx_battle::menu::bridge::ms_get_next_ap(&mut self.0, chr.cast_signed())
    }
    fn add(&mut self, chr: u32, n: u32) -> Result<(), String> {
        ffx_battle::minor::bridge::ms_save_add_ap(&mut self.0, chr, n);
        Ok(())
    }
}

/// The live save: reads from the arena, adds through the game's own `MsSaveAddAP` (game thread only).
struct ExecSave<'a>(&'a mut ffx_host::exec::Exec);

impl ApSave for ExecSave<'_> {
    fn level(&mut self, chr: u32) -> u8 {
        self.0.mem().read(ply(chr) + PLY_SPHERE_LEVEL)
    }
    fn ap(&mut self, chr: u32) -> u32 {
        self.0.mem().read(ply(chr) + PLY_AP)
    }
    fn total(&mut self, chr: u32) -> u32 {
        self.0.mem().read(ply(chr) + PLY_TOTAL_AP)
    }
    fn next(&mut self, chr: u32) -> i32 {
        let mut mem = self.0.mem();
        ffx_battle::menu::bridge::ms_get_next_ap(&mut mem, chr.cast_signed())
    }
    fn add(&mut self, chr: u32, n: u32) -> Result<(), String> {
        self.0
            .call_cdecl(MS_SAVE_ADD_AP, &[chr, n])
            .map(|_| ())
            .map_err(|e| format!("MsSaveAddAP failed: {e}"))
    }
}

// ---- the gate -------------------------------------------------------------------------------------------------

fn read_u8(src: &impl Source, at: u32) -> Option<u8> {
    let mut b = [0u8; 1];
    src.read(at, &mut b).then_some(b[0])
}

fn read_u32(src: &impl Source, at: u32) -> Option<u32> {
    let mut b = [0u8; 4];
    src.read(at, &mut b).then(|| u32::from_le_bytes(b))
}

/// Why AP can't be granted now, or `None` when they can: read on the game thread before the adds.
#[must_use]
pub fn gate(src: &impl Source) -> Option<&'static str> {
    use crate::map_jump::{BATTLE, BATTLE_PENDING, CURRENT_MAP, JUMP_REQUEST, MENU_ACTIVE_MASK, MENU_RESERVE};
    let Some(map) = read_u32(src, CURRENT_MAP) else {
        return Some("the game is not running");
    };
    // 0 before init, 23 the title, 0x15c/0x15d the opening and the attract movie
    if map == 0 || map == 23 || map == 0x15c || map == 0x15d {
        return Some("no game is loaded");
    }
    if read_u8(src, BATTLE).is_some_and(|v| v != 0) || read_u8(src, BATTLE_PENDING).is_some_and(|v| v != 0) {
        return Some("not in battle (the results pay AP there)");
    }
    if read_u32(src, MENU_ACTIVE_MASK).is_some_and(|v| v != 0)
        || read_u32(src, MENU_RESERVE).is_some_and(|v| v != u32::MAX)
    {
        return Some("not while a game menu is open");
    }
    if read_u32(src, SPHERE_GRID_RUNNING).is_some_and(|v| v != 0) {
        return Some("not while the sphere grid is open");
    }
    // a save sphere's screen, or a save on its way to disk: the save would be taken mid-change
    if read_u32(src, SAVE_MACHINE_STATE).is_some_and(|v| matches!(v, 1..=6 | 0x15..=0x1b))
        || (read_u32(src, SAVE_SCREEN_STATE).is_some_and(|v| v != 0)
            && read_u32(src, SAVE_SCREEN_IS_SAVE).is_some_and(|v| v == 1))
    {
        return Some("not while the save screen is open or a save is written");
    }
    if read_u32(src, JUMP_REQUEST).is_some_and(|v| v != 0) {
        return Some("not during a room change");
    }
    None
}

/// Whether `chr` has joined the party (`ply_save +0x2c` bit 0, `MsGetSavePlyJoin`).
fn joined(src: &impl Source, chr: u32) -> bool {
    read_u8(src, ply(chr) + PLY_FLAGS).is_some_and(|f| f & 1 != 0)
}

/// Checks a request before it is queued: `mask` (bit per member `0..MEMBERS`) and `amount` (1 to [`MAX_AMOUNT`],
/// or [`NEXT_LEVEL`]).
pub fn check_request(mask: u32, amount: u32) -> Result<(), String> {
    if mask == 0 || mask >> MEMBERS != 0 {
        return Err(format!("no such party member (mask 0x{mask:x}; members are 0 Tidus .. 6 Rikku)"));
    }
    if amount > MAX_AMOUNT {
        return Err(format!("the amount must be from 1 to {MAX_AMOUNT} (0: to the next sphere level)"));
    }
    Ok(())
}

/// The job: the gate, then each joined member of `mask` in order. One JSON object for the result.
pub(crate) fn run(exec: &mut ffx_host::exec::Exec, mask: u32, amount: u32) -> String {
    if let Some(why) = gate(exec.arena()) {
        return json!({ "ok": false, "error": why }).to_string();
    }
    let mut members = Vec::new();
    for chr in 0..MEMBERS {
        if mask & (1 << chr) == 0 {
            continue;
        }
        if !joined(exec.arena(), chr) {
            members.push(json!({ "chr": chr, "error": "not in the party" }));
            continue;
        }
        let save = &mut ExecSave(&mut *exec);
        let done = if amount == NEXT_LEVEL { grant_next(save, chr) } else { grant(save, chr, amount) };
        match done {
            Ok(g) => {
                eprintln!(
                    "ffx cheats: grant AP {} to member {chr}: added {}, dropped {}, S.Lv {} -> {}, AP {} -> {}",
                    g.asked, g.added, g.dropped, g.level_before, g.level_after, g.ap_before, g.ap_after
                );
                members.push(json!({
                    "chr": chr, "added": g.added, "dropped": g.dropped,
                    "level_before": g.level_before, "level_after": g.level_after,
                    "ap_before": g.ap_before, "ap_after": g.ap_after,
                }));
            }
            Err(e) => members.push(json!({ "chr": chr, "error": e })),
        }
    }
    let ok = members.iter().any(|m| m.get("error").is_none());
    let mut out = json!({ "ok": ok, "members": members });
    if !ok {
        out["error"] = json!("no party member could take AP");
    }
    out.to_string()
}

// ---- tickets ---------------------------------------------------------------------------------------------------

/// Results kept for the asker to pick up (older ones are forgotten).
const KEPT: usize = 32;

struct Tickets {
    next: i64,
    /// (ticket, result JSON once the job ran)
    done: VecDeque<(i64, Option<String>)>,
}

static TICKETS: Mutex<Tickets> = Mutex::new(Tickets { next: 0, done: VecDeque::new() });

fn tickets() -> std::sync::MutexGuard<'static, Tickets> {
    TICKETS.lock().unwrap_or_else(PoisonError::into_inner)
}

/// A new ticket, pending; `None` while [`KEPT`] tickets are all still pending. Only an answered ticket is forgotten
/// to make room: a pending one forgotten would be granted on the game thread and reported to its asker as unknown.
pub(crate) fn open_ticket() -> Option<i64> {
    let mut t = tickets();
    if t.done.len() >= KEPT {
        let answered = t.done.iter().position(|(_, r)| r.is_some())?;
        t.done.remove(answered);
    }
    t.next = t.next.checked_add(1).unwrap_or(1);
    let id = t.next;
    t.done.push_back((id, None));
    Some(id)
}

/// The job's answer for `ticket`.
pub(crate) fn close_ticket(ticket: i64, result: String) {
    let mut t = tickets();
    if let Some(slot) = t.done.iter_mut().find(|(id, _)| *id == ticket) {
        slot.1 = Some(result);
    }
}

/// `Some(None)` while pending, `Some(Some(json))` once done, `None` for an unknown (or forgotten) ticket.
pub(crate) fn ticket_result(ticket: i64) -> Option<Option<String>> {
    tickets().done.iter().find(|(id, _)| *id == ticket).map(|(_, r)| r.clone())
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_bridge::VecMem;

    const BASE: u32 = 0x0112_0000;
    const TABLE: u32 = 0x0114_0000;
    const PLY_ROM: u32 = 0x0112_a938;

    /// A save with one kernel `ply_rom` table (all members share `cubic`, `quadratic`, `linear`).
    fn save(level: u8, ap: u32, cubic: u8, quadratic: u8, linear: u8) -> MemSave<VecMem> {
        let mut m = VecMem::new(BASE, 0x30000);
        m.write(PLY_ROM, TABLE);
        // excel table: one segment, records 0..=17, stride 0x20, data at +0x20
        m.write(TABLE, 1i16);
        m.write(TABLE + 8, 0u16);
        m.write(TABLE + 10, 17u16);
        m.write(TABLE + 12, 0x20u16);
        m.write(TABLE + 14, 0u16);
        m.write(TABLE + 16, 0x20u32);
        for chr in 0..18 {
            let r = TABLE + 0x20 + 0x20 * chr;
            m.write(r + 0x11, cubic);
            m.write(r + 0x12, quadratic);
            m.write(r + 0x13, linear);
        }
        for chr in 0..MEMBERS {
            m.write(ply(chr) + PLY_SPHERE_LEVEL, level);
            m.write(ply(chr) + PLY_AP, ap);
            m.write(ply(chr) + PLY_TOTAL_AP, 5000u32);
            m.write(ply(chr) + PLY_FLAGS, 1u8);
        }
        MemSave(m)
    }

    fn next_cost(n: i32) -> i32 {
        ffx_battle::menu::next_ap(n, 1, 2, 10)
    }

    /// The battle results' count-up, step by step (`BtlEnd_CountApStep` + `BtlEnd_AddAP`), as the oracle for
    /// [`grant`].
    fn results_count_up(s: &mut MemSave<VecMem>, chr: u32, amount: u32) {
        let mut rest = amount;
        loop {
            let next = s.next(chr);
            let mut step = ffx_menu::tk::bridge::btl_end_count_step(next.cast_unsigned());
            if s.level(chr) >= 99 {
                break;
            }
            let more = if step >= rest {
                step = rest;
                false
            } else {
                true
            };
            let saved = s.ap(chr);
            let mut ap = step;
            if next <= saved.wrapping_add(ap).cast_signed() && s.level(chr) == 98 {
                ap = next.cast_unsigned().wrapping_sub(saved);
            }
            s.add(chr, ap).unwrap();
            rest -= step;
            if !more {
                break;
            }
        }
    }

    #[test]
    fn a_grant_pays_levels_as_the_battle_results_do() {
        for (level, ap, amount) in [(0u8, 0u32, 1u32), (0, 0, 10), (0, 9, 1), (3, 5, 777), (10, 0, 12_345), (40, 100, 250_000)] {
            let mut a = save(level, ap, 1, 2, 10);
            let mut b = save(level, ap, 1, 2, 10);
            let g = grant(&mut a, 2, amount).unwrap();
            results_count_up(&mut b, 2, amount);
            assert_eq!((a.level(2), a.ap(2), a.total(2)), (b.level(2), b.ap(2), b.total(2)), "level {level} ap {ap} +{amount}");
            assert_eq!(g.added + g.dropped, amount);
        }
    }

    #[test]
    fn levels_follow_the_cost_curve() {
        // level 0 costs next_ap(0) = 10: 10 AP is one level, 9 is none
        let mut s = save(0, 0, 1, 2, 10);
        assert_eq!(s.next(0), next_cost(0));
        let g = grant(&mut s, 0, 9).unwrap();
        assert_eq!((g.level_after, g.ap_after), (0, 9));
        let g = grant(&mut s, 0, 1).unwrap();
        assert_eq!((g.level_after, g.ap_after), (1, 0));
        // exactly the next three levels' costs: three levels, nothing over
        let cost: u32 = (1..4).map(|n| next_cost(n).cast_unsigned()).sum();
        let g = grant(&mut s, 0, cost).unwrap();
        assert_eq!((g.level_before, g.level_after, g.ap_after, g.added, g.dropped), (1, 4, 0, cost, 0));
    }

    #[test]
    fn at_98_the_step_to_99_is_cut_and_the_rest_dropped() {
        let mut s = save(98, 3, 1, 2, 10);
        let missing = s.next(1).cast_unsigned() - 3;
        let g = grant(&mut s, 1, missing + 500).unwrap();
        assert_eq!((g.level_after, g.ap_after), (99, 0));
        assert_eq!((g.added, g.dropped), (missing, 500));
        // at 99 everything is dropped
        let g = grant(&mut s, 1, 1000).unwrap();
        assert_eq!((g.added, g.dropped, g.level_after, g.ap_after), (0, 1000, 99, 0));
        // and the results agree
        let mut b = save(98, 3, 1, 2, 10);
        results_count_up(&mut b, 1, missing + 500);
        assert_eq!((b.level(1), b.ap(1)), (99, 0));
    }

    #[test]
    fn below_98_a_big_grant_stops_at_99() {
        let mut s = save(90, 0, 1, 2, 10);
        let g = grant(&mut s, 4, MAX_AMOUNT).unwrap();
        assert_eq!((g.level_after, g.ap_after), (99, 0));
        assert!(g.dropped > 0);
        let mut b = save(90, 0, 1, 2, 10);
        results_count_up(&mut b, 4, 2_000_000);
        assert_eq!((b.level(4), b.ap(4)), (99, 0));
    }

    #[test]
    fn other_members_are_untouched() {
        let mut s = save(5, 7, 1, 2, 10);
        grant(&mut s, 3, 5000).unwrap();
        for chr in [0, 1, 2, 4, 5, 6] {
            assert_eq!((s.level(chr), s.ap(chr), s.total(chr)), (5, 7, 5000), "member {chr}");
        }
    }

    #[test]
    fn requests_are_checked() {
        assert!(check_request(1, 100).is_ok());
        assert!(check_request(0x7f, MAX_AMOUNT).is_ok());
        assert!(check_request(0, 100).is_err());
        assert!(check_request(1 << 7, 100).is_err());
        assert!(check_request(1, NEXT_LEVEL).is_ok());
        assert!(check_request(1, MAX_AMOUNT + 1).is_err());
    }

    #[test]
    fn next_level_pays_exactly_one_sphere_level() {
        let mut s = save(7, 13, 1, 2, 10);
        let cost = s.next(5).cast_unsigned();
        let g = grant_next(&mut s, 5).unwrap();
        assert_eq!((g.level_before, g.level_after, g.ap_after, g.added), (7, 8, 0, cost - 13));
        let mut s = save(98, 0, 1, 2, 10);
        let g = grant_next(&mut s, 5).unwrap();
        assert_eq!((g.level_after, g.ap_after, g.dropped), (99, 0, 0));
        assert!(grant_next(&mut s, 5).unwrap_err().contains("99"));
    }

    struct Fake(std::collections::HashMap<u32, u8>);
    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            for (i, b) in out.iter_mut().enumerate() {
                *b = *self.0.get(&(addr + i as u32)).unwrap_or(&0);
            }
            true
        }
    }
    impl Fake {
        fn field() -> Self {
            let mut f = Fake(std::collections::HashMap::new());
            f.put32(crate::map_jump::CURRENT_MAP, 66);
            f.put32(crate::map_jump::MENU_RESERVE, u32::MAX);
            f
        }
        fn put32(&mut self, at: u32, v: u32) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.0.insert(at + i as u32, b);
            }
        }
    }

    #[test]
    fn the_gate_refuses_battle_menus_and_title() {
        assert_eq!(gate(&Fake::field()), None);
        let mut f = Fake::field();
        f.0.insert(crate::map_jump::BATTLE, 1);
        assert!(gate(&f).unwrap().contains("battle"));
        let mut f = Fake::field();
        f.0.insert(crate::map_jump::BATTLE_PENDING, 1);
        assert!(gate(&f).unwrap().contains("battle"));
        let mut f = Fake::field();
        f.put32(crate::map_jump::MENU_ACTIVE_MASK, 2);
        assert!(gate(&f).unwrap().contains("menu"));
        let mut f = Fake::field();
        f.put32(crate::map_jump::MENU_RESERVE, 3);
        assert!(gate(&f).unwrap().contains("menu"));
        let mut f = Fake::field();
        f.put32(SPHERE_GRID_RUNNING, 1);
        assert!(gate(&f).unwrap().contains("sphere grid"));
        let mut f = Fake::field();
        f.put32(crate::map_jump::JUMP_REQUEST, 1);
        assert!(gate(&f).unwrap().contains("room"));
        // name entry is a Triangle-menu slot (0x4000)
        let mut f = Fake::field();
        f.put32(crate::map_jump::MENU_ACTIVE_MASK, 0x4000);
        assert!(gate(&f).unwrap().contains("menu"));
        let mut f = Fake::field();
        f.put32(crate::map_jump::CURRENT_MAP, 23);
        assert!(gate(&f).unwrap().contains("no game"));
    }

    #[test]
    fn the_gate_refuses_the_save_screen_and_a_save_being_written() {
        for state in [1u32, 6, 0x15, 0x1b] {
            let mut f = Fake::field();
            f.put32(SAVE_MACHINE_STATE, state);
            assert!(gate(&f).unwrap().contains("save"), "save machine state {state:#x}");
        }
        let mut f = Fake::field();
        f.put32(SAVE_MACHINE_STATE, 7);
        assert_eq!(gate(&f), None, "a save machine at rest");
        let mut f = Fake::field();
        f.put32(SAVE_SCREEN_STATE, 1);
        f.put32(SAVE_SCREEN_IS_SAVE, 1);
        assert!(gate(&f).unwrap().contains("save screen"));
        let mut f = Fake::field();
        f.put32(SAVE_SCREEN_STATE, 1);
        assert_eq!(gate(&f), None, "a load screen state with no save");
    }

    #[test]
    fn tickets_answer_once_done_and_forget_old_ones() {
        // the store is process-wide: this is the only test that opens tickets
        let t = open_ticket().unwrap();
        assert_eq!(ticket_result(t), Some(None));
        close_ticket(t, "{\"ok\":true}".into());
        assert_eq!(ticket_result(t), Some(Some("{\"ok\":true}".into())));
        // KEPT more answered tickets push the first answer out
        for _ in 0..KEPT {
            let n = open_ticket().unwrap();
            close_ticket(n, "{}".into());
        }
        assert_eq!(ticket_result(t), None);
        // a pending ticket is never forgotten: with KEPT pending, a new one is refused until one is answered
        let mut pending = Vec::new();
        for _ in 0..KEPT {
            pending.push(open_ticket().expect("room while answered tickets remain"));
        }
        assert_eq!(open_ticket(), None, "every kept ticket is pending");
        for &p in &pending {
            assert_eq!(ticket_result(p), Some(None), "ticket {p} still pending");
        }
        close_ticket(pending[0], "{}".into());
        assert!(open_ticket().is_some(), "an answered ticket makes room");
        assert_eq!(ticket_result(pending[1]), Some(None));
    }
}
