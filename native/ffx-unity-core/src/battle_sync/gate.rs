// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B606, mp-battle-drive).

//! Whose turn it is to choose, in a battle [`super::drive`] holds or plays.
//!
//! **Seats.** Each actor slot has an [`Owner`] ([`seats`]). They count only in a shared battle (a driven one, or one
//! of this game's own while it is held), so the player's other battles are the game's as ever.
//!
//! **Menu point.** The game calls `TOSetBtlActiveChr` (`0x0089bb10`) once when an actor's turn needs a command. For an
//! actor this game's player does not command, the call is not passed on: no window opens and the turn waits, as it
//! waits for a player. The game never asks again, so a waiting turn is looked at anew in the game's own input step
//! (`MsBattleProcess_InputCue`, `0x00792a90`), where a changed seat is acted on.

use std::sync::atomic::Ordering;

use ffx_battle::process::bridge::MS_BATTLE_PROCESS_INPUT_CUE;
use ffx_battle::state::bridge::INPUT_CUE_COUNT;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

use super::drive::{ACTIVE, change, drive};
use super::{ARMED, SET_BTL_ACTIVE_CHR, lock, tell};

/// The actor slots with a seat: party and aeons 0..=0x11, monsters 0x14..=0x1b.
pub const SEATS: usize = 0x1c;
const MONSTERS: std::ops::Range<usize> = 0x14..SEATS;

/// Who chooses for an actor (`FFXU_BATTLE_OWNER_*`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u8)]
pub enum Owner {
    /// As without a seat: the player's menu for the party, their own mind for monsters.
    Game = 0,
    /// This game's player.
    Local = 1,
    /// Another game's player: the turn waits.
    Remote = 2,
    /// Nobody is left for it and the host decides: the turn waits.
    Host = 3,
}

impl Owner {
    fn of(byte: u8) -> Option<Self> {
        [Self::Game, Self::Local, Self::Remote, Self::Host].into_iter().find(|&o| o as u8 == byte)
    }
}

/// An event: a turn of a shared battle came to its menu point. `a` the actor, `b` its [`Owner`].
pub const EVENT_POINT: u32 = 8;

pub(super) struct Gate {
    seats: [Owner; SEATS],
    /// The (turn, actor) at its menu point with no window open.
    waiting: Option<(u32, u8)>,
}

impl Gate {
    pub(super) const NEW: Self = Self { seats: [Owner::Game; SEATS], waiting: None };

    /// A battle is over: nothing waits, and the seats stay for the next one.
    pub(super) fn end(&mut self) {
        self.waiting = None;
    }

    /// The seats go, a waiting turn stays: [`look_again`] finds it the game's own.
    pub(super) fn disarmed(&self) -> Self {
        Self { waiting: self.waiting, ..Self::NEW }
    }

    /// A turn waits.
    pub(super) fn waits_for_window(&self) -> bool {
        self.waiting.is_some()
    }

    fn owner(&self, actor: u8) -> Owner {
        self.seats.get(usize::from(actor)).copied().unwrap_or(Owner::Game)
    }

    /// Whether the actor's turn waits here for a command instead of the game's window.
    fn waits(&self, actor: u8) -> bool {
        match self.owner(actor) {
            Owner::Game => false,
            // the game's window has nothing for a monster
            Owner::Local => MONSTERS.contains(&usize::from(actor)),
            Owner::Remote | Owner::Host => true,
        }
    }
}

/// Seats every slot at once, one owner byte each. False, with the seats left as they were, while disarmed, for a wrong
/// count or an unknown owner.
pub fn seats(owners: &[u8]) -> bool {
    if owners.len() != SEATS || !ARMED.load(Ordering::Acquire) {
        return false;
    }
    let mut seats = [Owner::Game; SEATS];
    for (seat, &byte) in seats.iter_mut().zip(owners) {
        let Some(owner) = Owner::of(byte) else { return false };
        *seat = owner;
    }
    change(|d| d.gate.seats = seats);
    true
}

pub(super) fn register(table: &mut Table) {
    assert!(table.chain(SET_BTL_ACTIVE_CHR, Link::Rust(on_menu_point)));
    assert!(table.chain(MS_BATTLE_PROCESS_INPUT_CUE, Link::Rust(on_input_step)));
}

fn on_menu_point(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ACTIVE.load(Ordering::Acquire) || !e.is_main() {
        return next.call(e, args);
    }
    #[allow(clippy::cast_possible_truncation)] // an actor's slot
    let actor = args.arg(Conv::Cdecl, 0) as u8;
    let turn = lock().turn.turn;
    let (told, waits) = {
        let mut d = drive();
        if d.battle.is_none() {
            drop(d);
            return next.call(e, args);
        }
        let waits = d.gate.waits(actor);
        // looked at anew: the point was told
        let again = d.gate.waiting == Some((turn, actor));
        d.gate.waiting = waits.then_some((turn, actor));
        ((!again).then(|| d.gate.owner(actor)), waits)
    };
    if let Some(owner) = told {
        let update = e.shared().clock.frame();
        tell(|s| s.event(EVENT_POINT, update, [u32::from(actor), owner as u32, 0]));
    }
    if waits { Ret::eax(1) } else { next.call(e, args) }
}

/// The game's input step: a turn that waits is looked at anew before it.
fn on_input_step(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if ACTIVE.load(Ordering::Acquire) && e.is_main() {
        look_again(e);
    }
    next.call(e, args)
}

fn look_again(e: &mut Exec) {
    let turn = lock().turn.turn;
    let left = INPUT_CUE_COUNT.get(&e.mem());
    let open = change(|d| {
        let (waiting, actor) = d.gate.waiting?;
        if waiting != turn || left == 0 {
            // the turn is gone: the battle ended, or its actor cannot act any more
            d.gate.waiting = None;
            return None;
        }
        if d.gate.waits(actor) {
            return None;
        }
        if d.battle.is_none() {
            d.gate.waiting = None;
        }
        Some(actor)
    });
    if let Some(actor) = open {
        // the seat is this player's now: the game's call again, through the table
        let _ = e.call_cdecl(SET_BTL_ACTIVE_CHR, &[u32::from(actor)]);
    }
}

#[cfg(test)]
mod tests {
    use super::super::drive::tests::{driven, end_battle, in_field, kinds};
    use super::super::tests::fresh;
    use super::super::{EVENT_MENU, REGIST_INPUT_CUE, WINDOW_OPEN, arm, disarm};
    use super::*;
    use ffx_bridge::Mem as _;

    fn all(f: impl Fn(usize) -> Owner) -> Vec<u8> {
        (0..SEATS).map(|k| f(k) as u8).collect()
    }

    /// `actor`'s turn is accepted and comes to its menu point.
    fn turn(e: &mut Exec, actor: u32) {
        e.call_cdecl(REGIST_INPUT_CUE, &[actor, 0, 1, 0]).unwrap();
        INPUT_CUE_COUNT.set(&mut e.mem(), 1);
        e.call_cdecl(SET_BTL_ACTIVE_CHR, &[actor]).unwrap();
    }

    fn step(e: &mut Exec) {
        e.call_cdecl(MS_BATTLE_PROCESS_INPUT_CUE, &[]).unwrap();
    }

    fn window(e: &Exec) -> u32 {
        e.mem().read(WINDOW_OPEN)
    }

    /// The points told after `after`: (kind, actor, owner).
    fn points(after: u64) -> Vec<(u32, u32, u32)> {
        let points = kinds(after).into_iter().filter(|k| [EVENT_POINT, EVENT_MENU].contains(&k.0));
        points.map(|(kind, [a, b, _])| (kind, a, b)).collect()
    }

    #[test]
    fn a_remote_players_turn_waits_without_a_window() {
        let _one = fresh();
        let mut e = in_field();
        assert!(!seats(&all(|_| Owner::Game)), "disarmed");
        assert!(arm(0));
        assert!(seats(&all(|k| if k == 3 { Owner::Remote } else { Owner::Local })));
        driven(&mut e);
        turn(&mut e, 3);
        assert_eq!((window(&e), points(0)), (0, vec![(EVENT_POINT, 3, 2)]));
        (0..100).for_each(|_| step(&mut e));
        assert_eq!((window(&e), points(0).len()), (0, 1), "it waits, and is told once");
        // the seat comes over to this player: the window opens at the next input step
        assert!(seats(&all(|_| Owner::Local)));
        step(&mut e);
        assert_eq!((window(&e), points(0)), (1 << 3, vec![(EVENT_POINT, 3, 2), (EVENT_MENU, 3, 0)]));
        (0..3).for_each(|_| step(&mut e));
        assert_eq!(points(0).len(), 2);
        // this player's own turn
        e.mem().write(WINDOW_OPEN, 0u32);
        turn(&mut e, 4);
        assert_eq!((window(&e), &points(0)[2..]), (1 << 4, &[(EVENT_POINT, 4, 1), (EVENT_MENU, 4, 0)][..]));
        // a monster of this player's: a point, and no window, which has nothing for it
        e.mem().write(WINDOW_OPEN, 0u32);
        turn(&mut e, 0x15);
        assert_eq!((window(&e), &points(0)[4..]), (0, &[(EVENT_POINT, 0x15, 1)][..]));
    }

    #[test]
    fn a_turn_that_is_gone_waits_no_more() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0) && seats(&all(|_| Owner::Host)));
        driven(&mut e);
        turn(&mut e, 3);
        INPUT_CUE_COUNT.set(&mut e.mem(), 0);
        step(&mut e);
        assert_eq!(drive().gate.waiting, None);
        assert!(seats(&all(|_| Owner::Local)));
        step(&mut e);
        assert_eq!(window(&e), 0, "no window for a turn that is over");
        // disarmed while one waits: the player gets the window, or the battle would stand still for good
        assert!(seats(&all(|_| Owner::Remote)));
        turn(&mut e, 4);
        assert_eq!(window(&e), 0);
        disarm();
        step(&mut e);
        assert_eq!(window(&e), 1 << 4);
        assert!(!ACTIVE.load(Ordering::Acquire));
    }

    #[test]
    fn seats_count_only_in_a_shared_battle() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0) && seats(&all(|_| Owner::Remote)));
        // a battle of the player's own, not held: theirs
        e.call_cdecl(super::super::BATTLE_EXE, &[0, 6, 0, 0]).unwrap();
        turn(&mut e, 3);
        assert_eq!((window(&e), points(0)), (1 << 3, vec![(EVENT_MENU, 3, 0)]));
        e.mem().write(WINDOW_OPEN, 0u32);
        end_battle(&mut e);
        driven(&mut e);
        turn(&mut e, 3);
        assert_eq!(window(&e), 0);
        // refused seats change nothing
        for bad in [vec![0; SEATS - 1], vec![0; SEATS + 1], vec![4; SEATS]] {
            assert!(!seats(&bad));
        }
        step(&mut e);
        assert_eq!(window(&e), 0);
    }
}
