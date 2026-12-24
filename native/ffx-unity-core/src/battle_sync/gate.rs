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
//! (`MsBattleProcess_InputCue`, `0x00792a90`), where a changed seat is acted on, and a command that came meanwhile.
//!
//! **Fiends.** The game gives a monster's turn to its own mind when `MsCheckAutoInput(i, actor)` (`0x00792120`) says so,
//! from the actor's `+0xdf3`, which nothing else reads. For a seated monster the answer is no, so its turn comes to the
//! menu point as a party member's does.
//!
//! **Order.** A command queued for this menu point wins ([`super::commands`]) if the actor could have been given it
//! ([`super::allow`]); without one the seat decides. One that is refused is told, and nothing takes its place but the
//! plain command, if that waits behind it.
//!
//! **Number.** An actor can come to a menu point more than once in a turn (switched out and in again), so each is
//! numbered from 1 for its turn and actor, and a command is for one of them.
//!
//! **Handed back.** A turn that waited and is nobody else's any more is a party member's or a monster's: the first gets
//! the player's window, the second the plain command, so that its own mind chooses. The window is never a monster's.

use std::sync::atomic::Ordering;

use ffx_battle::input::bridge::MS_CHECK_AUTO_INPUT;
use ffx_battle::process::bridge::MS_BATTLE_PROCESS_INPUT_CUE;
use ffx_battle::state::bridge::INPUT_CUE_COUNT;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

use super::commands::{self, Queue};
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

/// An event: a turn of a shared battle came to its menu point. `a` the actor, `b` its [`Owner`], `point` its number.
pub const EVENT_POINT: u32 = 8;
/// An event: a queued command is none this actor could have been given, and was not used. `a` the actor, `b` why
/// ([`super::allow::Unfit`]), `point` the menu point's number. The turn goes on as if it had not come.
pub const EVENT_UNFIT: u32 = 11;

pub(super) struct Gate {
    seats: [Owner; SEATS],
    /// The menu point the battle is at, until a command is chosen or given.
    point: Option<Point>,
    /// The turn, and how many menu points each actor came to in it.
    points: (u32, [u32; SEATS]),
    pub(super) queue: Queue,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(super) struct Point {
    pub(super) turn: u32,
    pub(super) actor: u8,
    /// From 1 for its turn and actor.
    pub(super) number: u32,
    /// No window is open for it.
    waits: bool,
}

impl Gate {
    pub(super) const NEW: Self = Self { seats: [Owner::Game; SEATS], point: None, points: (0, [0; SEATS]), queue: Queue::NEW };

    /// A battle is over: nothing waits, and the seats stay for the next one.
    pub(super) fn end(&mut self) {
        *self = Self { seats: self.seats, ..Self::NEW };
    }

    /// The seats and the commands go, a waiting turn stays: [`look_again`] hands it back.
    pub(super) fn disarmed(&self) -> Self {
        Self { point: self.point, ..Self::NEW }
    }

    /// A turn waits.
    pub(super) fn waits_for_window(&self) -> bool {
        self.point.is_some_and(|p| p.waits)
    }

    /// The player chose for `actor` in the menu; the menu point's number, 0 when it was none of a shared battle.
    pub(super) fn chosen(&mut self, actor: u8) -> u32 {
        if self.point.is_some_and(|p| p.actor == actor) { self.close() } else { 0 }
    }

    /// The menu point has its command. What else was queued for it came too late.
    fn close(&mut self) -> u32 {
        let Some(p) = self.point.take() else { return 0 };
        self.queue.drop_for(&p);
        p.number
    }

    /// `actor` stands at a menu point in `turn`: a new one, or the same again (its window opens after all). And whether
    /// it is new.
    fn arrive(&mut self, turn: u32, actor: u8) -> (Point, bool) {
        let waits = self.waits(actor);
        let same = self.point.filter(|p| (p.turn, p.actor) == (turn, actor));
        let number = same.map_or_else(|| self.count(turn, actor), |p| p.number);
        let point = Point { turn, actor, number, waits };
        self.point = Some(point);
        (point, same.is_none())
    }

    fn count(&mut self, turn: u32, actor: u8) -> u32 {
        if self.points.0 != turn {
            self.points = (turn, [0; SEATS]);
        }
        self.points.1.get_mut(usize::from(actor)).map_or(1, |n| {
            *n += 1;
            *n
        })
    }

    /// How many of the actor's menu points in the running `turn` are over.
    pub(super) fn over(&self, turn: u32, actor: u8) -> u32 {
        let came = if self.points.0 == turn { self.points.1[usize::from(actor)] } else { 0 };
        let open = self.point.is_some_and(|p| (p.turn, p.actor) == (turn, actor));
        came - u32::from(open && came > 0)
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
    assert!(table.chain(MS_CHECK_AUTO_INPUT, Link::Rust(on_check_auto_input)));
}

/// Whether the actor chooses for itself: not a monster with a seat, in a shared battle.
fn on_check_auto_input(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !ACTIVE.load(Ordering::Acquire) || !e.is_main() {
        return ret;
    }
    let actor = args.arg(Conv::Cdecl, 0) as usize;
    let d = drive();
    let seated = d.battle.is_some() && MONSTERS.contains(&actor) && d.gate.seats[actor] != Owner::Game;
    if seated { Ret::eax(0) } else { ret }
}

fn on_menu_point(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ACTIVE.load(Ordering::Acquire) || !e.is_main() {
        return next.call(e, args);
    }
    #[allow(clippy::cast_possible_truncation)] // an actor's slot
    let actor = args.arg(Conv::Cdecl, 0) as u8;
    let turn = lock().turn.turn;
    let (point, new, owner) = {
        let mut d = drive();
        if d.battle.is_none() {
            drop(d);
            return next.call(e, args);
        }
        let (point, new) = d.gate.arrive(turn, actor);
        (point, new, d.gate.owner(actor))
    };
    if new {
        let update = e.shared().clock.frame();
        tell(|s| s.event_at(EVENT_POINT, update, [u32::from(actor), owner as u32, 0], point.number));
    }
    if give_queued(e, &point) || point.waits { Ret::eax(1) } else { next.call(e, args) }
}

/// Gives the first command queued for the menu point that fits; whether there was one.
fn give_queued(e: &mut Exec, point: &Point) -> bool {
    while let Some(command) = change(|d| d.gate.queue.take(point)) {
        if give(e, point, &command) {
            return true;
        }
    }
    false
}

/// Gives a queued command to the game, if it is one the actor could have been given; else says why not.
fn give(e: &mut Exec, point: &Point, command: &commands::Given) -> bool {
    let fit = commands::fit(&mut e.mem(), command);
    match fit {
        Ok(()) => {
            change(|d| d.gate.close());
            commands::apply(e, command, commands::FROM_QUEUE, point.number);
        }
        Err(why) => {
            let update = e.shared().clock.frame();
            tell(|s| s.event_at(EVENT_UNFIT, update, [u32::from(point.actor), why as u32, 0], point.number));
        }
    }
    fit.is_ok()
}

/// The game's input step: a turn at its menu point is looked at anew before it.
fn on_input_step(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if ACTIVE.load(Ordering::Acquire) && e.is_main() {
        look_again(e);
    }
    next.call(e, args)
}

/// What a turn at its menu point gets after all.
enum Then {
    Command(Point, commands::Given),
    /// Handed back to a monster: its own mind chooses.
    Plain(Point),
    /// Handed back to the player, or given to them.
    Window(u8),
}

fn look_again(e: &mut Exec) {
    let turn = lock().turn.turn;
    let left = INPUT_CUE_COUNT.get(&e.mem());
    let then = change(|d| {
        let point = d.gate.point?;
        if point.turn != turn || left == 0 {
            // the turn is gone: the battle ended, or its actor cannot act any more
            d.gate.point = None;
            return None;
        }
        if d.battle.is_none() {
            // not a shared battle any more: no seat counts and no command is taken, whatever was set since
            d.gate.point = None;
        } else if let Some(command) = d.gate.queue.take(&point) {
            return Some(Then::Command(point, command));
        } else if d.gate.waits(point.actor) {
            return None;
        }
        if !point.waits {
            return None;
        }
        if MONSTERS.contains(&usize::from(point.actor)) {
            d.gate.point = None;
            return Some(Then::Plain(point));
        }
        Some(Then::Window(point.actor))
    });
    match then {
        Some(Then::Command(point, command)) => {
            let _ = give(e, &point, &command) || give_queued(e, &point);
        }
        Some(Then::Plain(point)) => {
            let plain = commands::Given::plain(turn, point.actor, point.number);
            commands::apply(e, &plain, commands::FROM_HERE, point.number);
        }
        // the game's call again, through the table
        Some(Then::Window(actor)) => {
            let _ = e.call_cdecl(SET_BTL_ACTIVE_CHR, &[u32::from(actor)]);
        }
        None => {}
    }
}

#[cfg(test)]
pub(super) mod tests {
    use super::super::drive::tests::{driven, end_battle, in_field, kinds};
    use super::super::commands::tests::given;
    use super::super::tests::fresh;
    use super::super::{EVENT_MENU, REGIST_INPUT_CUE, WINDOW_OPEN, arm, disarm};
    use super::*;
    use ffx_bridge::Mem as _;

    pub(in super::super) fn all(f: impl Fn(usize) -> Owner) -> Vec<u8> {
        (0..SEATS).map(|k| f(k) as u8).collect()
    }

    /// `actor`'s turn is accepted and comes to its menu point.
    pub(in super::super) fn turn(e: &mut Exec, actor: u32) {
        e.call_cdecl(REGIST_INPUT_CUE, &[actor, 0, 1, 0]).unwrap();
        INPUT_CUE_COUNT.set(&mut e.mem(), 1);
        e.call_cdecl(SET_BTL_ACTIVE_CHR, &[actor]).unwrap();
    }

    pub(in super::super) fn step(e: &mut Exec) {
        e.call_cdecl(MS_BATTLE_PROCESS_INPUT_CUE, &[]).unwrap();
    }

    pub(in super::super) fn window(e: &Exec) -> u32 {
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
        assert_eq!(drive().gate.point, None);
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

    /// Every way a waiting turn comes back, for a party member and for a monster.
    #[test]
    fn a_turn_handed_back_is_the_players_or_the_monsters_own() {
        let _one = fresh();
        let mut e = in_field();
        let away = all(|_| Owner::Remote);
        let ways: [(&str, &dyn Fn()); 3] = [
            ("seat 0", &|| assert!(seats(&all(|_| Owner::Game)))),
            ("disarmed", &disarm),
            ("armed again", &|| {
                disarm();
                assert!(arm(0) && seats(&all(|_| Owner::Remote)));
            }),
        ];
        for (way, hand_back) in ways {
            for actor in [4, 0x15] {
                assert!(arm(0) && seats(&away));
                e.mem().write(WINDOW_OPEN, 0u32);
                driven(&mut e);
                turn(&mut e, actor);
                step(&mut e);
                let before = given(&e).0;
                assert_eq!(window(&e), 0);
                hand_back();
                (0..3).for_each(|_| step(&mut e));
                let (n, block, gil, flag) = given(&e);
                if actor == 4 {
                    assert_eq!((window(&e), n), (1 << 4, before), "{way}");
                } else {
                    let mut plain = [0; commands::BLOCK];
                    plain[0] = 0x15;
                    assert_eq!((window(&e), n, block, gil, flag), (0, before + 1, plain, 0, 0), "{way}");
                }
                assert_eq!(drive().gate.point.is_some(), actor == 4 && way == "seat 0", "{way}");
                end_battle(&mut e);
                disarm();
            }
        }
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

    #[test]
    fn a_seated_monster_does_not_choose_for_itself() {
        let _one = fresh();
        let mut e = in_field();
        // the test game's answer: every monster does
        let auto = |e: &mut Exec, i: u32| e.call_cdecl(MS_CHECK_AUTO_INPUT, &[i, 0]).unwrap();
        let answers = |e: &mut Exec| [3, 0x14, 0x15].map(|i| auto(e, i));
        assert!(arm(0) && seats(&all(|k| if k == 0x14 { Owner::Game } else { Owner::Host })));
        assert_eq!(answers(&mut e), [0, 1, 1], "no battle");
        e.call_cdecl(super::super::BATTLE_EXE, &[0, 6, 0, 0]).unwrap();
        assert_eq!(answers(&mut e), [0, 1, 1], "the player's own battle");
        end_battle(&mut e);
        driven(&mut e);
        assert_eq!(answers(&mut e), [0, 1, 0]);
        for owner in [Owner::Local, Owner::Remote] {
            assert!(seats(&all(|_| owner)));
            assert_eq!(answers(&mut e), [0, 0, 0]);
        }
        assert!(seats(&all(|_| Owner::Game)));
        assert_eq!(answers(&mut e), [0, 1, 1], "its own mind again");
        assert!(seats(&all(|_| Owner::Host)));
        disarm();
        assert_eq!(answers(&mut e), [0, 1, 1]);
    }
}
