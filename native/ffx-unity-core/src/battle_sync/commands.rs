// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B606, mp-battle-drive).

//! The commands of a tapped battle: what this game's player chose, told; and what another game's player chose, given.
//!
//! **Out.** The menu hands its choice to `MsSetBtlCommand(block, gil, flag)` (`0x00792d60`) in its own record
//! (`0x023cc040`). Each such call is told with the 0x48 bytes and the gil, in every tapped battle. A command the
//! game or this module makes comes in another block and is not the player's.
//!
//! **In.** [`submit`] queues a command for one menu point (turn, actor, number) of the running shared battle and checks
//! what needs no game. [`super::gate`] takes it at that menu point, before anyone is asked. There, on the game's thread
//! and against the battle as it is then, [`super::allow`] says whether the actor could have been given it, and [`apply`]
//! gives it to the same function.

use std::collections::VecDeque;
use std::sync::atomic::Ordering;

use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

use super::allow::{self, Unfit};
use super::drive::{change, drive};
use super::gate::Point;
use super::{ARMED, SEATS, WINDOW_OPEN, lock, tell};

/// `MsSetBtlCommand(block, gil, flag)` (cdecl): the actor's command joins the command cue. 0, or -1 when refused.
pub(super) const SET_BTL_COMMAND: u32 = 0x0079_2d60;
/// The record the command menu fills.
pub(super) const MENU_RECORD: u32 = 0x023c_c040;
pub const BLOCK: usize = 0x48;

/// `TOCloseBtlWindow(chr)` (cdecl): no window is open any more.
const CLOSE_WINDOW: u32 = 0x0089_ade0;
/// `TOSeqInitAllScene(i)` (cdecl): the window's pictures go.
const INIT_ALL_SCENE: u32 = 0x008a_e5a0;
/// `g_BtlWindowChr` (i16): whose window it is, 0xff nobody's.
const WINDOW_CHR: u32 = 0x023c_c088;
/// `g_BtlHelpWinOpen` (u8).
const HELP_OPEN: u32 = 0x0133_c93c;

/// An event: a command was given to the game. `a` the actor, `b` where it came from ([`FROM_MENU`], [`FROM_QUEUE`],
/// [`FROM_HERE`]), `c` 1 when the game took it, `point` its menu point's number. Its bytes: [`command`].
pub const EVENT_COMMAND: u32 = 9;
pub const FROM_MENU: u32 = 0;
pub const FROM_QUEUE: u32 = 1;
/// The plain command, given here to a monster whose turn waited for a player it no longer has.
pub const FROM_HERE: u32 = 2;

/// A command (`ffxu_battle_command` in `native/include/ffx_unity_core.h`).
#[repr(C)]
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Command {
    /// Its event's.
    pub seq: u64,
    pub battle: u32,
    pub turn: u32,
    /// Its menu point's number for the turn and actor, from 1; 0 in a battle that is not shared.
    pub point: u32,
    pub actor: u32,
    pub gil: i32,
    /// [`FROM_MENU`], [`FROM_QUEUE`] or [`FROM_HERE`].
    pub from: u32,
    /// The game took it.
    pub taken: u32,
    pub reserved: u32,
    pub block: [u8; BLOCK],
}

const _: () = assert!(size_of::<Command>() == 112);

/// The commands kept for a reader: more than it can fall behind by between two polls.
const KEPT: usize = 256;

/// The newest [`KEPT`] commands told.
pub(super) struct Told(VecDeque<Command>);

impl Told {
    pub(super) const fn new() -> Self {
        Self(VecDeque::new())
    }

    pub(super) fn keep(&mut self, c: Command) {
        if self.0.len() == KEPT {
            self.0.pop_front();
        }
        self.0.push_back(c);
    }
}

/// The command told by the event `seq`, while it is kept.
pub fn command(seq: u64) -> Option<Command> {
    lock().commands.0.iter().find(|c| c.seq == seq).copied()
}

/// Why [`submit`] refused a command (`FFXU_BATTLE_COMMAND_*`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u32)]
pub enum Reject {
    /// No shared battle runs, or another one than the command is for.
    NoBattle = 1,
    /// Not an actor's, not this actor's, or more than three entries.
    Bad = 2,
    /// Its menu point is over.
    Late = 3,
    /// Too many wait for turns to come.
    Full = 4,
    /// One waits for this menu point already, and this is not the plain one behind another.
    Duplicate = 5,
    /// More than [`AHEAD`] turns, or menu points, ahead.
    Far = 6,
}

/// The commands that may wait for turns to come. Those for the running turn always have room.
const WAITING: usize = 256;
/// How far ahead a command may be: a game that far behind is lost anyway.
const AHEAD: u32 = 64;

pub(super) struct Given {
    turn: u32,
    actor: u8,
    number: u32,
    gil: i32,
    block: [u8; BLOCK],
}

impl Given {
    /// The plain command: it leaves the choice to the game.
    pub(super) fn plain(turn: u32, actor: u8, number: u32) -> Self {
        Self { turn, actor, number, gil: 0, block: plain(actor) }
    }

    fn is_plain(&self) -> bool {
        self.gil == 0 && self.block == plain(self.actor)
    }

    fn is_for(&self, p: &Point) -> bool {
        (self.turn, self.actor, self.number) == (p.turn, p.actor, p.number)
    }
}

/// Whether the actor could have been given the command now.
pub(super) fn fit(mem: &mut impl ffx_bridge::Mem, c: &Given) -> Result<(), Unfit> {
    allow::check(mem, &c.block, c.gil)
}

/// The commands given for menu points to come, in the order they came: for each at most one, and the plain one behind it.
pub(super) struct Queue(VecDeque<Given>);

impl Queue {
    pub(super) const NEW: Self = Self(VecDeque::new());

    /// The next one for this menu point. Those for turns that are over go.
    pub(super) fn take(&mut self, p: &Point) -> Option<Given> {
        self.0.retain(|c| c.turn >= p.turn);
        let k = self.0.iter().position(|c| c.is_for(p))?;
        self.0.remove(k)
    }

    pub(super) fn drop_for(&mut self, p: &Point) {
        self.0.retain(|c| !c.is_for(p));
    }
}

/// The command that leaves the choice to the game: the actor and no entry.
fn plain(actor: u8) -> [u8; BLOCK] {
    let mut block = [0; BLOCK];
    block[0] = actor;
    block
}

/// Queues a command for `actor`'s menu point `number` (from 1) in turn `turn` of the shared battle `battle`; no `block`:
/// the plain one, with no gil. One is kept for each menu point, and it goes when that is over. A refused one
/// ([`super::gate::EVENT_UNFIT`]) makes room for another.
///
/// The plain one may also come behind another, and is used if that one is refused. The host sends it for a command that
/// was refused in the games ahead, and a game behind has both before it can say so itself. It never goes before the
/// other: when that one is good, the games ahead have played it and refused the plain one as late.
pub fn submit(
    battle: u32,
    turn: u32,
    actor: u32,
    number: u32,
    block: Option<&[u8; BLOCK]>,
    gil: i32,
) -> Result<(), Reject> {
    let Some(slot) = u8::try_from(actor).ok().filter(|&a| usize::from(a) < SEATS) else { return Err(Reject::Bad) };
    if turn == 0 || number == 0 || block.is_some_and(|b| b[0] != slot || b[3] > 3) {
        return Err(Reject::Bad);
    }
    let now = {
        let s = lock();
        (s.running && s.start.battle == battle).then_some(s.turn.turn)
    };
    let now = now.ok_or(Reject::NoBattle)?;
    let mut d = drive();
    if d.battle.is_none() {
        return Err(Reject::NoBattle);
    }
    let over = d.gate.over(turn, slot);
    if turn < now || number <= over {
        return Err(Reject::Late);
    }
    if turn - now > AHEAD || number - over > AHEAD {
        return Err(Reject::Far);
    }
    let (block, gil) = block.map_or((plain(slot), 0), |b| (*b, gil));
    let c = Given { turn, actor: slot, number, gil, block };
    let queue = &mut d.gate.queue.0;
    let mut waiting = queue.iter().filter(|q| (q.turn, q.actor, q.number) == (turn, slot, number));
    if waiting.any(|q| q.is_plain() || !c.is_plain()) {
        return Err(Reject::Duplicate);
    }
    if turn > now && queue.iter().filter(|q| q.turn > now).count() >= WAITING {
        return Err(Reject::Full);
    }
    queue.push_back(c);
    Ok(())
}

pub(super) fn register(table: &mut Table) {
    assert!(table.chain(SET_BTL_COMMAND, Link::Rust(on_set_command)));
}

fn on_set_command(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ARMED.load(Ordering::Acquire) || !e.is_main() {
        return next.call(e, args);
    }
    let at = args.arg(Conv::Cdecl, 0);
    if at != e.mem().rebase(MENU_RECORD) {
        return next.call(e, args);
    }
    let mut block = [0; BLOCK];
    e.mem().read_bytes(at, &mut block);
    let ret = next.call(e, args);
    // chosen: a command that comes now is too late for this menu point
    let point = change(|d| d.gate.chosen(block[0]));
    note(e, (FROM_MENU, point), block, args.arg(Conv::Cdecl, 1).cast_signed(), ret.eax == 0);
    ret
}

fn note(e: &Exec, (from, point): (u32, u32), block: [u8; BLOCK], gil: i32, taken: bool) {
    let update = e.shared().clock.frame();
    let (actor, taken) = (u32::from(block[0]), u32::from(taken));
    let c = Command { seq: 0, battle: 0, turn: 0, point, actor, gil, from, taken, reserved: 0, block };
    tell(|s| s.command(update, c));
}

/// Gives `c` to the game at its menu point `point`, as the menu does; a window open for the turn closes, as after the menu's
/// own skip command.
pub(super) fn apply(e: &mut Exec, c: &Given, from: u32, point: u32) {
    let at = e.alloc(BLOCK as u32);
    let taken = at != 0 && {
        e.mem().write_bytes(at, &c.block);
        let ret = e.call_cdecl(SET_BTL_COMMAND, &[at, c.gil.cast_unsigned(), 0]);
        e.release(at);
        matches!(ret, Ok(0))
    };
    close_window(e);
    note(e, (from, point), c.block, c.gil, taken);
}

/// Closes the command window, if one is open.
pub(super) fn close_window(e: &mut Exec) {
    if e.mem().read::<u32>(WINDOW_OPEN) == 0 {
        return;
    }
    let whose = i32::from(e.mem().read::<i16>(WINDOW_CHR));
    let _ = e.call_cdecl(CLOSE_WINDOW, &[whose.cast_unsigned()]);
    e.mem().write(HELP_OPEN, 0u8);
    let _ = e.call_cdecl(INIT_ALL_SCENE, &[2]);
    e.mem().write(WINDOW_CHR, 0xffu16);
}

#[cfg(test)]
pub(super) mod tests {
    use super::super::drive::tests::{driven, end_battle, in_field, kinds};
    use super::super::gate::tests::{all, step, turn, window};
    use super::super::allow::tests::{block, stage};
    use super::super::gate::{EVENT_POINT, EVENT_UNFIT, Owner, seats};
    use super::super::tests::fresh;
    use super::super::{EVENT_MENU, arm, disarm, status};
    use super::*;
    use ffx_host::table::{Entry, Port};

    /// What the test game's function was given last: the block, the gil, the flag.
    const GIVEN: u32 = 0x0200_0a00;
    /// Set: the cue is full.
    const CUE_FULL: u32 = GIVEN + 0x60;

    fn game_set_command(e: &mut Exec, args: &Args) -> Ret {
        let mut mem = e.mem();
        let block: [u32; BLOCK / 4] = mem.read(args.arg(Conv::Cdecl, 0));
        mem.write(GIVEN, block);
        mem.write(GIVEN + 0x48, args.arg(Conv::Cdecl, 1));
        mem.write(GIVEN + 0x4c, args.arg(Conv::Cdecl, 2));
        let n: u32 = mem.read(GIVEN + 0x50);
        mem.write(GIVEN + 0x50, n + 1);
        Ret::eax(if mem.read::<u8>(CUE_FULL) == 0 { 0 } else { u32::MAX })
    }

    pub(in super::super) fn register_game(table: &mut Table) {
        for (at, name, port) in [
            (SET_BTL_COMMAND, "test_set_command", game_set_command as fn(&mut Exec, &Args) -> Ret),
            (CLOSE_WINDOW, "test_close_window", |e, _| {
                e.mem().write(WINDOW_OPEN, 0u32);
                Ret::eax(0)
            }),
            (INIT_ALL_SCENE, "test_init_all_scene", |_, _| Ret::eax(0)),
        ] {
            table.register(at, Entry { name, conv: Conv::Cdecl, words: 4, port: Port::Exec(port) });
        }
    }

    /// (the calls so far, the block, gil and flag of the last).
    pub(in super::super) fn given(e: &Exec) -> (u32, [u8; BLOCK], i32, u32) {
        let mem = e.mem();
        let mut block = [0; BLOCK];
        mem.read_bytes(GIVEN, &mut block);
        (mem.read(GIVEN + 0x50), block, mem.read(GIVEN + 0x48), mem.read(GIVEN + 0x4c))
    }

    /// An attack of `actor` (3, 4 or 5) on the monster in slot `at`, as the menu gives it.
    fn attack(actor: u8, at: u8) -> [u8; BLOCK] {
        block(actor, &[(0x3000, 0xff, 1 << at)])
    }

    /// The events of a kind, each with its turn and its menu point's number.
    fn numbered(kind: u32) -> Vec<(u32, u32, u32)> {
        let mut events = [super::super::Event::default(); 64];
        let (n, _) = super::super::events_into(0, &mut events);
        events[..n].iter().filter(|e| e.kind == kind).map(|e| (e.turn, e.a, e.point)).collect()
    }

    /// The events of a kind.
    fn of(kind: u32) -> Vec<[u32; 3]> {
        kinds(0).into_iter().filter(|k| k.0 == kind).map(|k| k.1).collect()
    }

    /// A shared battle with every seat elsewhere.
    fn remote() -> Exec {
        let mut e = in_field();
        assert!(arm(0) && seats(&all(|_| Owner::Remote)));
        driven(&mut e);
        stage(&e);
        e
    }

    #[test]
    fn a_queued_command_wins_at_its_menu_point() {
        let _one = fresh();
        let mut e = remote();
        let battle = status().battle;
        let (first, second) = (block(3, &[(0x302a, 0x3121, 1 << 0x14)]), attack(4, 0x15));
        // a game behind has them early, and in any order
        assert_eq!(submit(battle, 2, 4, 1, Some(&second), 0), Ok(()));
        assert_eq!(submit(battle, 1, 3, 1, Some(&first), 500), Ok(()));
        turn(&mut e, 3);
        assert_eq!(given(&e), (1, first, 500, 0));
        assert_eq!((window(&e), of(EVENT_POINT), of(EVENT_COMMAND)), (0, vec![[3, 2, 0]], vec![[3, 1, 1]]));
        (0..5).for_each(|_| step(&mut e));
        assert_eq!(given(&e).0, 1, "once");
        turn(&mut e, 4);
        assert_eq!(given(&e), (2, second, 0, 0));
        // one that comes while its turn waits, and the plain one
        turn(&mut e, 5);
        (0..5).for_each(|_| step(&mut e));
        assert_eq!(given(&e).0, 2);
        assert_eq!(submit(battle, 3, 5, 1, None, 99), Ok(()));
        step(&mut e);
        assert_eq!(given(&e), (3, plain(5), 0, 0));
        assert_eq!((of(EVENT_POINT).len(), of(EVENT_COMMAND).len(), of(EVENT_MENU).len()), (3, 3, 0));
        // its bytes are kept with its event
        let last = super::super::status();
        let mut events = [super::super::Event::default(); 64];
        let (n, _) = super::super::events_into(0, &mut events);
        let told = events[..n].iter().rfind(|e| e.kind == EVENT_COMMAND).unwrap();
        let c = command(told.seq).unwrap();
        assert_eq!((c.battle, c.turn, c.actor, c.gil, c.from, c.taken), (battle, last.turn, 5, 0, FROM_QUEUE, 1));
        assert_eq!((c.block, c.point, told.point, command(told.seq + 1)), (plain(5), 1, 1, None));
    }

    /// An actor switched out and in again comes to its menu point twice in one turn: each command names its own.
    #[test]
    fn each_menu_point_of_a_turn_has_its_own_command() {
        let _one = fresh();
        let mut e = remote();
        let battle = status().battle;
        let (first, second) = (attack(3, 0x14), attack(3, 0x15));
        let again = |e: &mut Exec| e.call_cdecl(super::super::SET_BTL_ACTIVE_CHR, &[3]).unwrap();
        assert_eq!(submit(battle, 1, 3, 2, Some(&second), 0), Ok(()), "in any order");
        assert_eq!(submit(battle, 1, 3, 1, Some(&first), 0), Ok(()));
        turn(&mut e, 3);
        (0..5).for_each(|_| step(&mut e));
        assert_eq!(given(&e), (1, first, 0, 0), "one at a menu point");
        // one more for the first is too late, though the turn runs on
        assert_eq!(submit(battle, 1, 3, 1, None, 0), Err(Reject::Late));
        again(&mut e);
        assert_eq!(given(&e), (2, second, 0, 0));
        // a third one waits, told once, until its own comes
        again(&mut e);
        (0..5).for_each(|_| step(&mut e));
        assert_eq!(submit(battle, 1, 3, 2, None, 0), Err(Reject::Late));
        assert_eq!((given(&e).0, submit(battle, 1, 3, 3, None, 0)), (2, Ok(())));
        step(&mut e);
        assert_eq!((given(&e).0, status().turn, window(&e)), (3, 1, 0));
        let points = vec![(1, 3, 1), (1, 3, 2), (1, 3, 3)];
        assert_eq!((numbered(EVENT_POINT), numbered(EVENT_COMMAND)), (points.clone(), points));
        // the next turn counts anew
        turn(&mut e, 3);
        assert_eq!(numbered(EVENT_POINT)[3], (2, 3, 1));
    }

    #[test]
    fn a_menu_point_has_one_command() {
        let _one = fresh();
        let mut e = remote();
        let battle = status().battle;
        let (first, second) = (attack(3, 0x14), attack(3, 0x15));
        assert_eq!(submit(battle, 1, 3, 1, Some(&first), 0), Ok(()));
        for block in [Some(&first), Some(&second)] {
            assert_eq!(submit(battle, 1, 3, 1, block, 0), Err(Reject::Duplicate));
        }
        turn(&mut e, 3);
        assert_eq!(given(&e), (1, first, 0, 0), "the first valid one");
    }

    /// Review 2: a game that is behind has a bad command and the host's plain one before its menu point. It must end up
    /// where a game that was there in time did: the bad one refused, the plain one played.
    #[test]
    fn the_plain_command_waits_behind_another() {
        let _one = fresh();
        let mut e = remote();
        let battle = status().battle;
        let (bad, good) = (attack(3, 0x17), attack(4, 0x14));
        assert_eq!(submit(battle, 1, 3, 1, Some(&bad), 0), Ok(()));
        assert_eq!(submit(battle, 1, 3, 1, None, 0), Ok(()));
        // behind the plain one nothing would ever be used
        for block in [None, Some(&attack(3, 0x14)), Some(&plain(3))] {
            assert_eq!(submit(battle, 1, 3, 1, block, 0), Err(Reject::Duplicate));
        }
        turn(&mut e, 3);
        assert_eq!(given(&e), (1, plain(3), 0, 0), "at once: nobody is asked again");
        assert_eq!((of(EVENT_UNFIT), of(EVENT_COMMAND)), (vec![[3, Unfit::Target as u32, 0]], vec![[3, 1, 1]]));
        assert_eq!((window(&e), submit(battle, 1, 3, 1, None, 0)), (0, Err(Reject::Late)));
        // behind a good one it is not used: a game that was there in time refused it as late
        assert_eq!(submit(battle, 2, 4, 1, Some(&good), 0), Ok(()));
        assert_eq!(submit(battle, 2, 4, 1, Some(&plain(4)), 0), Ok(()), "the same one, as bytes");
        turn(&mut e, 4);
        (0..5).for_each(|_| step(&mut e));
        assert_eq!((given(&e), of(EVENT_UNFIT).len()), ((2, good, 0, 0), 1));
        e.call_cdecl(super::super::SET_BTL_ACTIVE_CHR, &[4]).unwrap();
        (0..5).for_each(|_| step(&mut e));
        assert_eq!(given(&e).0, 2, "nor is it left for the next menu point");
        // both come while the turn waits, before the next update
        turn(&mut e, 5);
        assert_eq!(submit(battle, 3, 5, 1, Some(&attack(5, 0x17)), 0), Ok(()));
        assert_eq!(submit(battle, 3, 5, 1, None, 0), Ok(()));
        step(&mut e);
        assert_eq!((given(&e), of(EVENT_UNFIT).len()), ((3, plain(5), 0, 0), 2));
        // the player's own window does not open for a turn that is resolved already
        assert!(seats(&all(|_| Owner::Local)));
        assert_eq!(submit(battle, 4, 3, 1, Some(&bad), 0), Ok(()));
        assert_eq!(submit(battle, 4, 3, 1, None, 0), Ok(()));
        turn(&mut e, 3);
        assert_eq!((given(&e), window(&e), of(EVENT_MENU).len()), ((4, plain(3), 0, 0), 0, 0));
    }

    #[test]
    fn commands_that_cannot_be_are_refused() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0));
        let b = attack(3, 0x14);
        assert_eq!(submit(0, 1, 3, 1, Some(&b), 0), Err(Reject::NoBattle), "no battle");
        // the player's own battle
        e.call_cdecl(super::super::BATTLE_EXE, &[0, 6, 0, 0]).unwrap();
        assert_eq!(submit(status().battle, 1, 3, 1, Some(&b), 0), Err(Reject::NoBattle));
        end_battle(&mut e);
        driven(&mut e);
        let battle = status().battle;
        assert_eq!(submit(battle - 1, 1, 3, 1, Some(&b), 0), Err(Reject::NoBattle), "the battle before");
        let mut four = b;
        four[3] = 4;
        for (turn, actor, point, block) in [
            (1, 4, 1, &b),
            (1, 0x103, 1, &b),
            (0, 3, 1, &b),
            (1, 3, 0, &b),
            (1, 3, 1, &four),
            (1, 0x1c, 1, &attack(0x1c, 0)),
        ] {
            assert_eq!(submit(battle, turn, actor, point, Some(block), 0), Err(Reject::Bad), "{turn} {actor:#x} {point}");
        }
        turn(&mut e, 3);
        turn(&mut e, 4);
        assert_eq!(submit(battle, 1, 3, 1, Some(&b), 0), Err(Reject::Late));
        // they go with the battle
        assert_eq!(submit(battle, 3, 5, 1, None, 0), Ok(()));
        end_battle(&mut e);
        assert_eq!(submit(battle, 2, 3, 1, Some(&b), 0), Err(Reject::NoBattle));
        driven(&mut e);
        [3, 4, 5].into_iter().for_each(|actor| turn(&mut e, actor));
        assert_eq!(given(&e).0, 0);
        disarm();
        assert_eq!(submit(status().battle, 9, 3, 1, Some(&b), 0), Err(Reject::NoBattle));
    }

    /// Commands for turns to come never keep out the one that is needed now.
    #[test]
    fn the_running_turn_always_has_room() {
        let _one = fresh();
        let mut e = remote();
        let battle = status().battle;
        turn(&mut e, 3);
        for far in [66, 1000, u32::MAX] {
            assert_eq!(submit(battle, far, 3, 1, None, 0), Err(Reject::Far));
        }
        for point in [AHEAD + 1, u32::MAX] {
            assert_eq!(submit(battle, 1, 3, point, None, 0), Err(Reject::Far), "{point}");
        }
        assert_eq!(submit(battle, 65, 3, 1, None, 0), Ok(()), "64 ahead");
        for k in 1..WAITING as u32 {
            assert_eq!(submit(battle, 2 + k / 8, k % 8, 1, None, 0), Ok(()), "{k}");
        }
        assert_eq!(submit(battle, 60, 3, 1, None, 0), Err(Reject::Full));
        assert_eq!(submit(battle, 1, 3, 1, None, 0), Ok(()));
        step(&mut e);
        assert_eq!(given(&e), (1, plain(3), 0, 0));
        // the next turn has one of its own among them, and room for others
        turn(&mut e, 4);
        assert_eq!((given(&e).0, submit(battle, 2, 0x14, 1, None, 0)), (2, Ok(())));
    }

    /// A command the actor could not have been given: told, not used, nothing in its place.
    #[test]
    fn an_unfit_command_is_told_and_the_turn_waits_on() {
        let _one = fresh();
        let mut e = remote();
        let battle = status().battle;
        // it was queued before its turn, and the turn comes
        assert_eq!(submit(battle, 1, 3, 1, Some(&attack(3, 0x17)), 0), Ok(()));
        turn(&mut e, 3);
        (0..5).for_each(|_| step(&mut e));
        assert_eq!((given(&e).0, window(&e), of(EVENT_COMMAND)), (0, 0, vec![]));
        assert_eq!((of(EVENT_UNFIT), numbered(EVENT_UNFIT)), (vec![[3, Unfit::Target as u32, 0]], vec![(1, 3, 1)]));
        // another while it waits; then one that fits, for the same menu point
        assert_eq!(submit(battle, 1, 3, 1, Some(&attack(3, 0x14)), 7), Ok(()));
        (0..5).for_each(|_| step(&mut e));
        assert_eq!((given(&e).0, of(EVENT_UNFIT)[1]), (0, [3, Unfit::Gil as u32, 0]));
        assert_eq!(submit(battle, 1, 3, 1, Some(&attack(3, 0x14)), 0), Ok(()));
        step(&mut e);
        assert_eq!(given(&e), (1, attack(3, 0x14), 0, 0));
        assert_eq!((of(EVENT_POINT).len(), of(EVENT_UNFIT).len(), of(EVENT_COMMAND)), (1, 2, vec![[3, 1, 1]]));
        // what it was when it was sent does not count: the target is gone when the turn comes
        assert_eq!(submit(battle, 2, 4, 1, Some(&attack(4, 0x15)), 0), Ok(()));
        let monster = ffx_battle::actor::bridge::ms_get_chr(&e.mem(), 0x15);
        e.mem().write(monster + 0xdcc, 1u8);
        turn(&mut e, 4);
        assert_eq!((given(&e).0, of(EVENT_UNFIT).len()), (1, 3));
        // the plain one always resolves it
        assert_eq!(submit(battle, 2, 4, 1, None, 0), Ok(()));
        step(&mut e);
        assert_eq!(given(&e), (2, plain(4), 0, 0));
        // at the player's own window it changes nothing: the window opens, and stays
        assert!(seats(&all(|_| Owner::Local)));
        assert_eq!(submit(battle, 3, 5, 1, Some(&attack(5, 0x17)), 0), Ok(()));
        turn(&mut e, 5);
        assert_eq!((window(&e), of(EVENT_UNFIT).len()), (1 << 5, 4));
        assert_eq!(submit(battle, 3, 5, 1, Some(&attack(5, 0x17)), 0), Ok(()));
        step(&mut e);
        assert_eq!((window(&e), given(&e).0, of(EVENT_UNFIT).len()), (1 << 5, 2, 5));
    }

    #[test]
    fn a_command_for_an_open_window_closes_it() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0) && seats(&all(|_| Owner::Local)));
        driven(&mut e);
        let battle = status().battle;
        turn(&mut e, 3);
        e.mem().write(WINDOW_CHR, 3i16);
        e.mem().write(HELP_OPEN, 1u8);
        assert_eq!(window(&e), 1 << 3);
        // the owner's time is up
        assert_eq!(submit(battle, 1, 3, 1, None, 0), Ok(()));
        step(&mut e);
        assert_eq!(given(&e), (1, plain(3), 0, 0));
        assert_eq!((window(&e), e.mem().read::<i16>(WINDOW_CHR), e.mem().read::<u8>(HELP_OPEN)), (0, 0xff, 0));
        // chosen in the menu first: one that waited for this menu point goes, and one that comes after it is late
        turn(&mut e, 4);
        let chosen = attack(4, 0x14);
        assert_eq!(submit(battle, 2, 4, 1, None, 0), Ok(()));
        e.mem().write_bytes(MENU_RECORD, &chosen);
        e.call_cdecl(SET_BTL_COMMAND, &[MENU_RECORD, 1234, 0]).unwrap();
        e.mem().write(WINDOW_OPEN, 0u32);
        assert_eq!(given(&e), (2, chosen, 1234, 0));
        assert_eq!(submit(battle, 2, 4, 1, None, 0), Err(Reject::Late));
        (0..5).for_each(|_| step(&mut e));
        assert_eq!((given(&e).0, of(EVENT_COMMAND)), (2, vec![[3, 1, 1], [4, 0, 1]]));
        assert_eq!(numbered(EVENT_COMMAND), [(1, 3, 1), (2, 4, 1)]);
        // switched out and in again: the late one is not played at the second menu point
        e.call_cdecl(super::super::SET_BTL_ACTIVE_CHR, &[4]).unwrap();
        (0..5).for_each(|_| step(&mut e));
        assert_eq!((given(&e).0, window(&e)), (2, 1 << 4));
    }

    #[test]
    fn a_menus_choice_is_told_in_every_tapped_battle() {
        let _one = fresh();
        let mut e = in_field();
        let menu = |e: &mut Exec, b: &[u8; BLOCK]| {
            e.mem().write_bytes(MENU_RECORD, b);
            e.call_cdecl(SET_BTL_COMMAND, &[MENU_RECORD, 77, 0]).unwrap()
        };
        let b = attack(3, 0x44);
        assert_eq!(menu(&mut e, &b), 0);
        assert_eq!(kinds(0), [], "disarmed");
        assert!(arm(0));
        menu(&mut e, &b);
        assert_eq!(kinds(0), [], "no battle");
        e.call_cdecl(super::super::BATTLE_EXE, &[0, 6, 0, 0]).unwrap();
        turn(&mut e, 3);
        menu(&mut e, &b);
        // the game's own block
        e.mem().write_bytes(GIVEN + 0x100, &b);
        e.call_cdecl(SET_BTL_COMMAND, &[GIVEN + 0x100, 0, 0]).unwrap();
        assert_eq!(of(EVENT_COMMAND), [[3, FROM_MENU, 1]]);
        e.mem().write(CUE_FULL, 1u8);
        assert_eq!(menu(&mut e, &b), u32::MAX);
        assert_eq!(of(EVENT_COMMAND)[1], [3, FROM_MENU, 0], "the game refused it");
    }
}
