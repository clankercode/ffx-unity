// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane mp-duel-six-actor-spike).

//! A duel: one battle fought by six party members, three a side, as the desktop multiplayer mod plays it (its
//! `Pvp/*.Pure.cs`, `Game/PvpBattleGame.cs` and `Game/FullPartyGame.cs`, public domain). Both games must decide alike,
//! so every rule here is that mod's; `docs/multiplayer-duel-engine.md` lists them.
//!
//! **What it is to the game.** A battle on one stage ([`STAGE`]) whose save block has team A in front and team B at the
//! head of the reserve. When the game has set its actors up, team B joins the battle's party at places 3 to 5, which are
//! team A's own mirrored through the middle of the arena. The stage's one monster is hidden and out of the battle.
//!
//! **Sides.** The game takes every party member for a friend. What asks for a side is answered by team instead: the
//! target window's masks, groups and lists, the selectors "the monsters" and "the party" of `MsGetChrBit`, the direction
//! everyone faces, and whether the battle is over. The game's auto-battle cannot be told, so a duel has none.
//!
//! **Gate.** Every hook reads one atomic ([`ON`]) and calls `next`. It is set from the start of a duel's battle
//! ([`begin`], from a driven start only) until the game has freed that battle. The tap's arm is not asked: a duel that
//! stops being shared halfway is still a battle of six.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, MutexGuard, PoisonError};

use ffx_battle::actor::bridge::{CHR_TOP, MS_GET_CHR_BIT, TURN_ACTOR, ms_get_chr};
use ffx_battle::menu::bridge::{END_FORCED, MS_GET_BATTLE_END_STATUS, PARTY};
use ffx_battle::pos::bridge::POS_FILE;
use ffx_battle::read::bridge::{MS_CALC_CHR_DIR_ALL, MS_SET_RAM_CHR_DATA};
use ffx_battle::save_param::bridge::MS_SET_RAM_CHR;
use ffx_battle::state::bridge::{COMMAND_CUE, COMMAND_CUE_COUNT, CUE_SIZE, STATUS, UNDERWATER};
use ffx_bridge::Mem;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

use super::{BATTLE_EXE, LIVE, SAVE_BLOCK, SAVE_BLOCK_LEN, SET_BTL_ACTIVE_CHR, SLOTS, fnv1a, lock, weapon_slots};

/// The stage every duel is fought on: the Calm Lands' open plain, with one monster.
pub const STAGE: u32 = 0x01a9_0005;

/// `TOBtlMakeTargetListBit()`: the target window's two side masks from its lists; how many are in them.
const MAKE_TARGET_LIST_BIT: u32 = 0x0089_85b0;
/// `TOBtlMakeTargetGroupBit()`: its groups from the masks.
const MAKE_TARGET_GROUP_BIT: u32 = 0x0089_8490;
/// `TOBtlCtrlChrNum()`: the two lists, every frame a window is open.
const CTRL_CHR_NUM: u32 = 0x0089_1140;
/// `MsBattleProcess()`: one step of the battle.
const BATTLE_PROCESS: u32 = 0x0079_0c10;
/// `MsSetChrVisible(i, on)` and `MsSetChrVisibleAppear(i, on)`: two of the four requests a model needs to be drawn.
const SET_CHR_VISIBLE: u32 = 0x0079_6660;
const SET_CHR_VISIBLE_APPEAR: u32 = 0x0079_66a0;
/// `MsSetCommandUse(i, command, on)`: takes a command from an actor.
const SET_COMMAND_USE: u32 = 0x0079_b470;
/// `MsGetChrBtlPos(i, vec4)`: 0 for no actor of this battle.
const GET_CHR_BTL_POS: u32 = 0x0079_48e0;
/// `canUseAutoBattle()`: 0 in the story's battles without it. Asked every frame, right after the F4 key: at 0 the game
/// switches its auto-battle off and says so.
const CAN_USE_AUTO_BATTLE: u32 = 0x0078_6f50;

/// The actor whose command is chosen (u8), the party's, the monsters' and both masks, how the command groups its targets
/// and its 28 groups (the monsters' from 20).
const COMMAND_ACTOR: u32 = 0x0133_d0d0;
const MASKS: u32 = 0x0133_d0d4;
const TARGET_MODE: u32 = 0x0133_d0e0;
const GROUPS: u32 = 0x0133_d0e4;
const MONSTER_GROUPS: usize = 20;
/// The actor whose window is open (i16), and the lists: a count, then up to [`LISTED`] slots (u16).
const WINDOW_ACTOR: u32 = 0x023c_c088;
const LISTS: [u32; 2] = [0x0133_f0d8, 0x0133_f0ec];
const LISTED: usize = 8;
/// `g_BtlPartyExtra`: the battle's reserve.
const RESERVE: u32 = 0x0112_c8a3;
/// `g_BtlEscapeRule` (u8): 2 lets every Escape and Flee succeed. No battle's start or end writes it.
const ESCAPE_RULE: u32 = 0x0112_c9ff;
const ALWAYS: u8 = 2;
/// `g_BtlAbilityMap`: what a change of weapon or armor works a character's values out of, [`ABILITIES`] bytes each.
const ABILITY_MAP: u32 = 0x0113_5e00;
const ABILITIES: usize = 0x1c;

/// In the save block: the party (3), the reserve (17), the commands all characters share, the items' IDs and counts.
const IN_PARTY: usize = 0x3d58;
const OUT_PARTY: usize = 0x3d5b;
const SHARED: usize = 0x3d6c;
const SHARED_LEN: usize = 0x20;
const ITEM_IDS: usize = 0x3ecc;
const ITEM_COUNTS: usize = 0x40cc;
/// 0x70 IDs of two bytes and as many counts.
const BAG: usize = 0x150;

// An actor's bytes.
const ID: u32 = 0x0e;
const IN_PLACE: u32 = 0x10;
const NO_APPEAR: u32 = 0x407;
const FACINGS: [u32; 3] = [0x514, 0x518, 0x49c];
const PLACES: [u32; 3] = [0x4fc, 0x500, 0x509];
const STATS: u32 = 0x5a8;
const HP: u32 = 0x5d0;
/// Statuses (u16), and Auto-Life among them.
const STATUSES: u32 = 0x616;
const AUTO_LIFE: u16 = 0x200;
const IN_BATTLE: u32 = 0xdc8;
const KO: u32 = 0xdcc;
const FLED: u32 = 0xdcd;
const STONE: u32 = 0xdce;
const ACTIVE: u32 = 0xdd3;

/// The command Auto-Life queues for the actor it brings back (`MsAutoRelifeProcess`), on itself.
const AUTO_LIFE_COMMAND: u16 = 0x311f;

const MONSTERS: std::ops::Range<u32> = 0x14..0x1c;
const NOBODY: u8 = 0xff;
/// A side's places on the stage.
const SIDE: usize = 3;
/// `MsGetChrBit`'s selectors for the monsters and the party in the battle.
const THE_MONSTERS: u32 = 0xffff_fff1;
const THE_PARTY: u32 = 0xffff_fff2;
/// Switch, the two summons and Grand Summon. Escape and Flee stay: they give the duel up.
const TAKEN: [u32; 4] = [0x3002, 0x3100, 0x3117, 0x3118];
/// The game's end kind for a duel that is decided: a win, for which nobody gets anything, as no monster fell.
const WIN: u8 = 2;

/// A side of a duel. As the protocol writes it: 0 the challenger's, 1 the other's (3 is nobody).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u8)]
pub enum Team {
    A = 0,
    B = 1,
}

impl Team {
    fn other(self) -> Self {
        match self {
            Self::A => Self::B,
            Self::B => Self::A,
        }
    }
}

/// How a duel ended (`FFXU_DUEL_RESULT_*`, the protocol's numbers).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u32)]
pub enum Outcome {
    /// Both teams stand.
    None = 0,
    AWins = 1,
    BWins = 2,
    Draw = 3,
    AForfeits = 4,
    BForfeits = 5,
}

/// [`Setup::flags`]: who comes back by Auto-Life is not out. Only when both games play by it (`FFXU_DUEL_AUTO_LIFE`).
pub const REVIVES: u8 = 1;

/// What a duel is beyond its Start (`ffxu_battle_duel` in `native/include/ffx_unity_core.h`).
#[repr(C)]
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Setup {
    /// One to three characters (0 to 6) a side, 0xff past them.
    pub team_a: [u8; SIDE],
    pub team_b: [u8; SIDE],
    /// The characters whose record in `abilities` counts, a bit each.
    pub given: u8,
    /// [`REVIVES`].
    pub flags: u8,
    /// Team B's own of what the save block has once: the commands all its characters share, and its items.
    pub shared_b: [u8; SHARED_LEN],
    pub bag_b: [u8; BAG],
    /// `g_BtlAbilityMap`'s records of the six.
    pub abilities: [[u8; ABILITIES]; 7],
}

const _: () = assert!(size_of::<Setup>() == 572);

impl Setup {
    /// Whether it is a duel on `block`: teams the game can hold, in the block's party lists as the load needs them.
    pub(super) fn fits(&self, block: &[u8]) -> bool {
        let count = |team: &[u8; SIDE]| team.iter().take_while(|&&c| c != NOBODY).count();
        let whole = |team: &[u8; SIDE]| count(team) > 0 && team[count(team)..].iter().all(|&c| c == NOBODY);
        let six = || self.duelists();
        let known = six().all(|c| c <= 6);
        known
            && whole(&self.team_a)
            && whole(&self.team_b)
            && six().fold(0u8, |m, c| m | 1 << c).count_ones() as usize == six().count()
            && self.flags & !REVIVES == 0
            && self.given & 0x80 == 0
            && block.len() == SAVE_BLOCK_LEN
            && block[IN_PARTY..][..SIDE] == self.team_a
            && block[OUT_PARTY..].starts_with(&self.team_b[..count(&self.team_b)])
    }

    fn members(&self, team: Team) -> impl Iterator<Item = u8> + use<> {
        let of = if team == Team::A { self.team_a } else { self.team_b };
        of.into_iter().filter(|&c| c != NOBODY)
    }

    /// Team A's, then team B's.
    fn duelists(&self) -> impl Iterator<Item = u8> + use<> {
        self.members(Team::A).chain(self.members(Team::B))
    }

    fn team(&self, actor: u32) -> Option<Team> {
        [Team::A, Team::B].into_iter().find(|&t| self.members(t).any(|c| u32::from(c) == actor))
    }

    fn mask(&self, team: Team) -> u32 {
        self.members(team).fold(0, |m, c| m | 1 << c)
    }

    /// The characters' own records, for the changes of gear in the battle: right after the game worked its own out.
    pub(super) fn write_abilities(&self, mem: &mut impl Mem) {
        for (record, c) in self.abilities.iter().zip(0u32..).filter(|(_, c)| self.given >> c & 1 != 0) {
            mem.write_bytes(ABILITY_MAP + ABILITIES as u32 * c, record);
        }
    }
}

/// Where a duel stands (`ffxu_battle_duel_state` in `native/include/ffx_unity_core.h`).
#[repr(C)]
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Status {
    /// 0 none yet, 1 its battle loads, 2 its six are in place, 3 over.
    pub stage: u32,
    /// [`Outcome`].
    pub result: u32,
    /// The side that left: 0 A, 1 B, 3 none.
    pub forfeit: u32,
    /// The hidden monsters, a bit each.
    pub hidden: u32,
}

const _: () = assert!(size_of::<Status>() == 16);

/// One duel's battle, from its start until the game has freed it.
pub(super) struct Run {
    setup: Setup,
    /// Team A's items as the duel began; both bags are hashed as they were then.
    bag_a: [u8; BAG],
    /// Its six are in place.
    loaded: bool,
    /// It ends undecided at the next look.
    off: bool,
    forfeit: Option<Team>,
    /// The first result told, whatever becomes of the actors after it.
    result: Outcome,
    /// The stage's monsters, a bit each.
    hidden: u32,
    escape_rule_was: Option<u8>,
    /// The save's shared commands, while team B's stand in their place.
    shared_was: Option<[u8; SHARED_LEN]>,
    /// The places of six, and room for a vector: this duel's block of the game's heap, or 0.
    places: u32,
}

/// [`Run::places`]: six places and six ways out of 16 bytes, then one vector.
const PLACES_LEN: u32 = 2 * 6 * 16;

/// One actor as the end of a duel looks at it.
#[derive(Debug, Clone, Copy)]
struct Stand {
    actor: u32,
    able: bool,
    fled: bool,
}

/// `revives` ([`REVIVES`]): who has Auto-Life left, or is being brought back by it, is not out. The game KOs such an actor
/// like any other, takes its statuses and queues [`AUTO_LIFE_COMMAND`] for it, all in one step (`MsDamageCheckDeath`); the
/// entry stays in the queue until the command is over, and by then the actor has HP again. Between the blows of one command
/// it has no HP, is not KO'd yet and still has the status.
fn stand(mem: &impl Mem, actor: u32, revives: bool) -> Stand {
    let a = ms_get_chr(mem, actor);
    let on = |o: u32| mem.read::<u8>(a.wrapping_add(o)) != 0;
    let fled = on(FLED);
    let whole = on(IN_BATTLE) && on(LIVE as u32) && on(ACTIVE) && !on(KO) && !on(STONE);
    let lives = mem.read::<i32>(a.wrapping_add(HP)) > 0
        || revives && mem.read::<u16>(a.wrapping_add(STATUSES)) & AUTO_LIFE != 0;
    let comes_back = revives && on(KO) && auto_life_queued(mem, actor);
    Stand { actor, able: !fled && (whole && lives || comes_back), fled }
}

/// Whether the command that Auto-Life brings `actor` back with is queued, or runs.
/// The count is an `i8` the game caps at `0x3E` (`MsInsertInputCue`); a wild count must not walk the next globals.
fn auto_life_queued(mem: &impl Mem, actor: u32) -> bool {
    let base = COMMAND_CUE.ptr(mem).addr;
    let n = i32::from(COMMAND_CUE_COUNT.get(mem)).clamp(0, 0x3e) as u32;
    (0..n)
        .map(|k| base + CUE_SIZE * k)
        .any(|e| u32::from(mem.read::<u8>(e)) == actor && mem.read::<u16>(e + 8) == AUTO_LIFE_COMMAND)
}

/// A side that left has lost, then one with somebody fled, then one with nobody able. Flee marks both teams as fled:
/// then it is the side of `turn`, whose command it was.
fn outcome(setup: &Setup, forfeit: Option<Team>, turn: u32, stands: impl Iterator<Item = Stand>) -> Outcome {
    let forfeits = |t| if t == Team::A { Outcome::AForfeits } else { Outcome::BForfeits };
    if let Some(t) = forfeit {
        return forfeits(t);
    }
    let (mut able, mut fled) = ([false; 2], [false; 2]);
    for s in stands {
        let Some(t) = setup.team(s.actor) else { continue };
        fled[t as usize] |= s.fled;
        able[t as usize] |= s.able && !s.fled;
    }
    match fled {
        [true, true] => return setup.team(turn).map_or(Outcome::Draw, forfeits),
        [true, false] => return Outcome::AForfeits,
        [false, true] => return Outcome::BForfeits,
        [false, false] => {}
    }
    match able {
        [true, true] => Outcome::None,
        [false, false] => Outcome::Draw,
        [true, false] => Outcome::AWins,
        [false, true] => Outcome::BWins,
    }
}

impl Run {
    /// The duel `setup` on the Start's save block.
    pub(super) fn new(setup: Setup, block: &[u8]) -> Self {
        let mut bag_a = [0; BAG];
        let (ids, counts) = bag_a.split_at_mut(ITEM_IDS_LEN);
        ids.copy_from_slice(&block[ITEM_IDS..][..ITEM_IDS_LEN]);
        counts.copy_from_slice(&block[ITEM_COUNTS..][..BAG - ITEM_IDS_LEN]);
        Self {
            setup,
            bag_a,
            loaded: false,
            off: false,
            forfeit: None,
            result: Outcome::None,
            hidden: 0,
            escape_rule_was: None,
            shared_was: None,
            places: 0,
        }
    }

    fn status(&self, stage: u32) -> Status {
        Status { stage, result: self.result as u32, forfeit: self.left().into(), hidden: self.hidden }
    }

    /// What `MsGetBattleEndStatus` says: nothing while both sides stand, then the win. An end the game was told to make
    /// (`forced`, a leave's) stays the game's.
    fn end_status(&mut self, mem: &mut impl Mem, native: u32, turn: u32) -> u32 {
        if !self.loaded && !self.off && self.forfeit.is_none() {
            return native;
        }
        if self.result == Outcome::None {
            self.result = if self.off {
                Outcome::Draw
            } else {
                let revives = self.setup.flags & REVIVES != 0;
                outcome(&self.setup, self.forfeit, turn, self.setup.duelists().map(|c| stand(mem, c.into(), revives)))
            };
        }
        let forced = END_FORCED.get(mem);
        if forced != 0 && forced != WIN {
            return native;
        }
        if self.result == Outcome::None {
            return 0;
        }
        END_FORCED.set(mem, WIN);
        WIN.into()
    }

    /// [`forfeit`], of this duel.
    fn leave(&mut self, who: u32) -> bool {
        if self.result != Outcome::None || self.off || self.forfeit.is_some() {
            return false;
        }
        match who {
            0 => self.forfeit = Some(Team::A),
            1 => self.forfeit = Some(Team::B),
            OFF => self.off = true,
            _ => return false,
        }
        true
    }

    /// The hash of a duel's turn goes on from the battle's: each live actor's eight values, both bags as the duel began,
    /// and the side that left.
    fn hash(&self, h: u32, stats: &[[u8; 8]]) -> u32 {
        let h = stats.iter().fold(h, |h, s| fnv1a(h, s));
        let h = fnv1a(fnv1a(h, &self.bag_a), &self.setup.bag_b);
        fnv1a(h, &[self.left()])
    }

    /// The side that left, as the protocol writes it.
    fn left(&self) -> u8 {
        self.forfeit.map_or(3, |t| t as u8)
    }
}

const ITEM_IDS_LEN: usize = 0xe0;
/// [`forfeit`]'s number for a duel that is called off.
const OFF: u32 = 2;

fn stats(mem: &impl Mem) -> Vec<[u8; 8]> {
    let top = CHR_TOP.get(mem);
    let records = (0..SLOTS).map(|i| top.wrapping_add(i * super::RECORD as u32));
    records.filter(|a| mem.read::<u8>(a + LIVE as u32) != 0).map(|a| mem.read(a + STATS)).collect()
}

/// A duel that was accepted and whose battle has not started yet.
struct Waiting {
    /// Its request's number: what becomes of an earlier one is nothing to it.
    number: u64,
    /// Who gave it up meanwhile ([`forfeit`]'s `who`).
    left: Option<u32>,
}

struct State {
    run: Option<Run>,
    waiting: Option<Waiting>,
    /// A forfeit taken for a request whose battle has not started, keyed by that request's number.
    /// [`dropped`] and [`disarmed`] clear [`waiting`] and must not clear this: [`begin`] applies it whenever
    /// the number matches. A drop of another number does not erase it.
    pending_left: Option<(u64, u32)>,
    /// The last duel, once it is over; nothing yet from the moment another one was accepted.
    last: Status,
}

const NO_DUEL: Status = Status { stage: 0, result: 0, forfeit: 3, hidden: 0 };

static STATE: Mutex<State> =
    Mutex::new(State { run: None, waiting: None, pending_left: None, last: NO_DUEL });
/// A duel's battle runs: the one gate every hook here reads first. Changed under [`STATE`]'s lock.
static ON: AtomicBool = AtomicBool::new(false);

/// Never held while the game's code runs, and the last lock taken where there are two.
fn state() -> MutexGuard<'static, State> {
    STATE.lock().unwrap_or_else(PoisonError::into_inner)
}

/// Something of the running duel, `None` without one.
fn with<R>(f: impl FnOnce(&mut Run) -> R) -> Option<R> {
    if !ON.load(Ordering::Acquire) { None } else { state().run.as_mut().map(f) }
}

/// The same once its six are in place, on the game's own thread.
fn fought<R>(e: &Exec, f: impl FnOnce(&mut Run) -> R) -> Option<R> {
    if !ON.load(Ordering::Acquire) || !e.is_main() {
        return None;
    }
    state().run.as_mut().filter(|r| r.loaded).map(f)
}

/// Whether a duel's battle runs, from its start until the game has freed it.
pub fn on() -> bool {
    ON.load(Ordering::Acquire)
}

/// The request `number` for a duel was accepted. From here on [`forfeit`] reaches it, and the last duel's result is gone.
pub(super) fn asked(number: u64) {
    let mut s = state();
    s.waiting = Some(Waiting { number, left: None });
    s.last = NO_DUEL;
}

/// The request `number` came to nothing. No duel's, or an earlier one's: nothing changes.
pub(super) fn dropped(number: u64) {
    state().waiting.take_if(|w| w.number == number);
}

/// Nothing is asked for any more.
pub(super) fn disarmed() {
    state().waiting = None;
}

/// A duel with a run, for a test that ends it. `Run` stays private.
#[cfg(test)]
pub(super) fn test_begin(e: &mut Exec) {
    begin(e, Run::new(tests::setup(&[0], &[3]), &tests::block([0, 1, 2], &[3])), 3);
}

/// The battle that starts now is this duel, asked for by the request `number`. Who gave it up since then is out of it,
/// including a forfeit [`dropped`] or [`disarmed`] cleared off [`waiting`] before this call.
pub(super) fn begin(e: &mut Exec, mut run: Run, number: u64) {
    over(e);
    let mut s = state();
    let from_waiting = s.waiting.take_if(|w| w.number == number).and_then(|w| w.left);
    let from_pending = s.pending_left.take_if(|(n, _)| *n == number).map(|(_, who)| who);
    if let Some(who) = from_waiting.or(from_pending) {
        run.leave(who);
    }
    s.run = Some(run);
    ON.store(true, Ordering::Release);
}

/// The duel's battle is freed, or did not start: what it changed outside the battle goes back.
pub(super) fn over(e: &mut Exec) {
    let run = {
        let mut s = state();
        ON.store(false, Ordering::Release);
        let Some(run) = s.run.take() else { return };
        // one that was accepted already is the newest: nobody takes this result for its own
        s.last = if s.waiting.is_some() { NO_DUEL } else { run.status(3) };
        run
    };
    if let Some(was) = run.escape_rule_was {
        e.mem().write(ESCAPE_RULE, was);
    }
    if run.places != 0 {
        e.release(run.places);
    }
    // else the game frees the battle next, its weapons' effects with it. When the battle is already gone,
    // nothing calls `op_et_weapon_free_all`, so the extra slots' units go here.
    if STATUS.get(&e.mem()) == 0 {
        weapon_slots::free_extra(e);
    }
    ffx_host::log::note(&format!("ffx duel: over, {:?}", run.result));
}

/// The game stopped: its memory is gone.
pub(super) fn reset() {
    let mut s = state();
    s.run = None;
    s.waiting = None;
    s.pending_left = None;
    s.last = NO_DUEL;
    ON.store(false, Ordering::Release);
    drop(s);
    weapon_slots::clear();
}

/// Where the running duel stands, else the last one; nothing yet for one that was accepted and has not started.
pub fn status() -> Status {
    let s = state();
    s.run.as_ref().map_or(s.last, |r| r.status(if r.loaded { 2 } else { 1 }))
}

/// Ends the running duel at the game's next look: `who` 0 or 1 is the team that left it (the other has won), 2 calls it
/// off, which nobody wins. One that was accepted and has not started keeps it, and ends as soon as it is loaded and begins.
/// False without a duel, for another number, or when it is decided already.
pub fn forfeit(who: u32) -> bool {
    let mut s = state();
    if let Some(r) = &mut s.run {
        return r.leave(who);
    }
    match &mut s.waiting {
        Some(w) if w.left.is_none() && who <= OFF => {
            let number = w.number;
            w.left = Some(who);
            // kept by number: a later drop or disarm of `waiting` must not lose a forfeit already taken
            s.pending_left = Some((number, who));
            true
        }
        _ => false,
    }
}

/// The hash of a turn: the battle's own `h`, and a duel's part after it.
pub(super) fn hash(mem: &impl Mem, h: u32) -> u32 {
    if !ON.load(Ordering::Acquire) {
        return h;
    }
    let stats = stats(mem);
    with(|r| r.hash(h, &stats)).unwrap_or(h)
}

/// What the duel's part of the hash goes over now but for the bags: the values, then the side that left. Empty without one.
pub(super) fn state_bytes(mem: &impl Mem) -> Vec<u8> {
    let Some(left) = with(|r| r.left()) else { return Vec::new() };
    stats(mem).into_iter().flatten().chain([left]).collect()
}

/// The sides of the running duel as `actor` sees them: its own team's slots, and the other's. `None` when it is on none.
pub(super) fn sides(actor: u32) -> Option<[u32; 2]> {
    with(|r| r.setup.team(actor).map(|t| [r.setup.mask(t), r.setup.mask(t.other())])).flatten()
}

type Hook = fn(&mut Exec, &Args, Next) -> Ret;

const HOOKS: [(u32, Hook); 13] = [
    (BATTLE_EXE, on_battle_exe),
    (MS_SET_RAM_CHR_DATA, on_set_ram_chr_data),
    (MS_SET_RAM_CHR, on_set_ram_chr),
    (MS_CALC_CHR_DIR_ALL, on_calc_chr_dir_all),
    (MS_GET_CHR_BIT, on_get_chr_bit),
    (MS_GET_BATTLE_END_STATUS, on_get_battle_end_status),
    (CTRL_CHR_NUM, on_ctrl_chr_num),
    (MAKE_TARGET_LIST_BIT, on_make_target_list_bit),
    (MAKE_TARGET_GROUP_BIT, on_make_target_group_bit),
    (BATTLE_PROCESS, on_battle_process),
    (SET_BTL_ACTIVE_CHR, on_battle_process),
    (crate::hidden::ANIMATE, on_animate),
    (CAN_USE_AUTO_BATTLE, on_can_use_auto_battle),
];

/// Chains stack, the last one added running first: after the driver's hooks, so before them.
pub(super) fn register(table: &mut Table) {
    for (at, hook) in HOOKS {
        assert!(table.chain(at, Link::Rust(hook)), "no port at {at:#x}");
    }
    weapon_slots::register(table);
}

// ---- the load

/// Another battle starts: the last duel's is freed with it.
fn on_battle_exe(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if ON.load(Ordering::Acquire) && e.is_main() && args.arg(Conv::Cdecl, 0) == 0 {
        over(e);
    }
    next.call(e, args)
}

/// The frame boundary: a duel's battle that is over.
fn on_animate(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if ON.load(Ordering::Acquire) && e.is_main() && STATUS.get(&e.mem()) == 0 {
        over(e);
    }
    next.call(e, args)
}

/// The game has set up every actor of the battle: team B joins it. Once a duel: a second set-up would take the duel's own
/// escape rule for the player's, and lose the first block of places.
fn on_set_ram_chr_data(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !ON.load(Ordering::Acquire) || !e.is_main() {
        return ret;
    }
    let first = |r: &mut Run| (!r.loaded && r.places == 0).then_some(r.setup);
    let Some(setup) = with(first).flatten() else { return ret };
    let places = e.alloc(PLACES_LEN + 16);
    let mut mem = e.mem();
    let placed = if places == 0 { Err("no memory for its places") } else { place(&mut mem, &setup, places) };
    let hidden = MONSTERS
        .filter(|&i| mem.read::<u16>(ms_get_chr(&mem, i).wrapping_add(ID)) != 0xffff)
        .fold(0, |m, i| m | 1 << i);
    with(|r| {
        r.places = places;
        match placed {
            Ok(()) => {
                r.hidden = hidden;
                r.escape_rule_was.get_or_insert(mem.read(ESCAPE_RULE));
                mem.write(ESCAPE_RULE, ALWAYS);
                r.loaded = true;
            }
            // never on the duels' stage; the battle ends at the game's first look, undecided
            Err(_) => r.off = true,
        }
    });
    match placed {
        Ok(()) => {
            keep(e);
            ffx_host::log::note(&format!("ffx duel: {:?} against {:?}", setup.team_a, setup.team_b));
        }
        Err(why) => eprintln!("ffx duel: called off: {why}"),
    }
    ret
}

/// Team B's characters into the battle, at the places after team A's, which are made in `at`.
fn place(mem: &mut impl Mem, setup: &Setup, at: u32) -> Result<(), &'static str> {
    let lead = setup.members(Team::A).next().ok_or("nobody in team A")?;
    let group: u8 = mem.read(ms_get_chr(mem, lead.into()).wrapping_add(PLACES[0]));
    if UNDERWATER.get(mem) != 0 {
        return Err("a battle under water");
    }
    places_of_six(mem, group, at)?;
    let mut party = PARTY.get(mem);
    let mut reserve: [u8; 17] = mem.read(RESERVE);
    for (c, k) in setup.members(Team::B).zip(SIDE as u8..) {
        let a = ms_get_chr(mem, c.into());
        for o in PLACES {
            mem.write(a.wrapping_add(o), [group, PLACE_KIND, k]);
        }
        mem.write(a.wrapping_add(IN_PLACE), 1u8);
        mem.write(a.wrapping_add(IN_BATTLE), 1u8);
        party[usize::from(k)] = c;
        if let Some(r) = reserve.iter_mut().find(|r| **r == c) {
            *r = NOBODY;
        }
    }
    PARTY.set(mem, party);
    mem.write(RESERVE, reserve);
    Ok(())
}

/// A party member's place on the stage (`MsBtlGetPos`).
const PLACE_KIND: u8 = 3;

type Point = [f32; 4];

/// The stage has places for three. The group's record gets tables of six instead: its own three places and ways out, then
/// each of them mirrored through the middle between the party and the monsters. The file is the battle's own copy, and
/// `MsBtlGetPos` finds every place by the record, whoever asks.
fn places_of_six(mem: &mut impl Mem, group: u8, at: u32) -> Result<(), &'static str> {
    let file = POS_FILE.get(mem);
    let byte = |p: u32| mem.read::<u8>(p);
    if file == 0 || byte(file) != 0 || group >= byte(file + 1).min(0x7f) {
        return Err("no such group of places");
    }
    let record = file + 0x60 * u32::from(group);
    let (three, monsters) = (byte(record + 4), byte(record + 6));
    if usize::from(three) != SIDE || !(1..=8).contains(&monsters) {
        return Err("not a stage for three against some");
    }
    let table = |o: u32, n: u8| -> Vec<Point> {
        let at = file.wrapping_add(mem.read(record + o));
        (0..u32::from(n)).map(|k| mem.read::<[u32; 4]>(at.wrapping_add(16 * k)).map(f32::from_bits)).collect()
    };
    let (front, out, foes) = (table(0x10, three), table(0x14, three), table(0x20, monsters));
    let middle = middle(&front, &foes);
    for (k, points) in [front, out].into_iter().enumerate() {
        let to = at + 6 * 16 * k as u32;
        let six = points.iter().copied().chain(points.iter().map(|&p| mirrored(p, middle)));
        for (n, p) in (0u32..).zip(six) {
            mem.write(to + 16 * n, p.map(f32::to_bits));
        }
        mem.write(record + 0x10 + 4 * k as u32, to.wrapping_sub(file));
    }
    mem.write(record + 4, 2 * SIDE as u8);
    Ok(())
}

/// The middle (x and z) between the centres of the two sides' places.
fn middle(front: &[Point], foes: &[Point]) -> [f32; 2] {
    let centre = |of: &[Point], c: usize| of.iter().map(|p| p[c]).sum::<f32>() / of.len() as f32;
    [0, 2].map(|c| (centre(front, c) + centre(foes, c)) / 2.0)
}

fn mirrored([x, y, z, w]: Point, [mx, mz]: [f32; 2]) -> Point {
    [2.0 * mx - x, y, 2.0 * mz - z, w]
}

/// An actor of team B is set up from the save's shared commands: from its own team's, for as long as that takes.
fn on_set_ram_chr(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ON.load(Ordering::Acquire) || !e.is_main() {
        return next.call(e, args);
    }
    let actor = args.arg(Conv::Cdecl, 1);
    let mut mem = e.mem();
    let at = SAVE_BLOCK + SHARED as u32;
    let swapped = with(|r| {
        let theirs = r.setup.team(actor) == Some(Team::B) && r.shared_was.is_none();
        if theirs {
            r.shared_was = Some(mem.read(at));
            mem.write(at, r.setup.shared_b);
        }
        theirs
    });
    let ret = next.call(e, args);
    if swapped == Some(true)
        && let Some(was) = with(|r| r.shared_was.take()).flatten()
    {
        e.mem().write(at, was);
    }
    ret
}

/// Everyone faces the middle of the other team.
fn on_calc_chr_dir_all(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    let Some((setup, vec)) = fought(e, |r| (r.setup, r.places + PLACES_LEN)) else { return ret };
    let mut at = |c: u8| -> Option<[f32; 2]> {
        let found = e.call_cdecl(GET_CHR_BTL_POS, &[c.into(), vec]).is_ok_and(|r| r != 0);
        let p = e.mem().read::<[u32; 4]>(vec).map(f32::from_bits);
        (found && p[..3].iter().all(|v| v.is_finite())).then_some([p[0], p[2]])
    };
    let teams = [Team::A, Team::B].map(|t| setup.members(t).map(|c| (c, at(c))).collect::<Vec<_>>());
    for (mine, theirs) in [(0, 1), (1, 0)] {
        let points: Vec<_> = teams[theirs].iter().filter_map(|m| m.1).collect();
        for &(c, me) in &teams[mine] {
            let Some(angle) = me.and_then(|me| facing(me, &points)) else { continue };
            let mut mem = e.mem();
            let a = ms_get_chr(&mem, c.into());
            FACINGS.into_iter().for_each(|o| mem.write(a.wrapping_add(o), angle.to_bits()));
        }
    }
    ret
}

/// The game's angle from `me` to the middle of `points`; `None` when there is none or that is where it stands.
fn facing(me: [f32; 2], points: &[[f32; 2]]) -> Option<f32> {
    if points.is_empty() {
        return None;
    }
    let [dx, dz] = [0, 1].map(|c| points.iter().map(|p| p[c]).sum::<f32>() / points.len() as f32 - me[c]);
    (dx * dx + dz * dz > 1e-6).then(|| dz.atan2(dx))
}

// ---- the battle

/// Before each step of the battle and each menu: the monster stays hidden (the end of a command shows every model again)
/// and out of the battle, and the taken commands stay taken (setting an actor up gives them back).
fn on_battle_process(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if ON.load(Ordering::Acquire) && e.is_main() && STATUS.get(&e.mem()) != 0 {
        keep(e);
    }
    next.call(e, args)
}

fn keep(e: &mut Exec) {
    let Some((setup, hidden)) = fought(e, |r| (r.setup, r.hidden)) else { return };
    for i in MONSTERS.filter(|i| hidden >> i & 1 != 0) {
        // a call fails only as the run ends
        let _ = e.call_cdecl(SET_CHR_VISIBLE, &[i, 0]);
        let _ = e.call_cdecl(SET_CHR_VISIBLE_APPEAR, &[i, 0]);
        let mut mem = e.mem();
        let a = ms_get_chr(&mem, i);
        mem.write(a.wrapping_add(IN_BATTLE), 0u8);
        mem.write(a.wrapping_add(NO_APPEAR), 1u8);
    }
    for c in setup.duelists() {
        for command in TAKEN {
            let _ = e.call_cdecl(SET_COMMAND_USE, &[c.into(), command, 1]);
        }
    }
}

/// "The monsters" are the other team of whoever asks, "the party" its own: those in the battle and not fled.
fn on_get_chr_bit(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    let selector = args.arg(Conv::Cdecl, 1);
    if ![THE_MONSTERS, THE_PARTY].contains(&selector) {
        return ret;
    }
    let asks = args.arg(Conv::Cdecl, 0) & 0xff;
    let side = fought(e, |r| {
        let mine = r.setup.team(asks)?;
        Some(r.setup.mask(if selector == THE_PARTY { mine } else { mine.other() }))
    });
    let Some(side) = side.flatten() else { return ret };
    let mem = e.mem();
    let there = |i: &u32| {
        let a = ms_get_chr(&mem, *i);
        mem.read::<u8>(a.wrapping_add(IN_BATTLE)) != 0 && mem.read::<u8>(a.wrapping_add(FLED)) == 0
    };
    Ret::eax((0..7).filter(|i| side >> i & 1 != 0).filter(there).fold(0, |m, i| m | 1 << i))
}

/// The game's own auto-battle (F4) takes the other team, who are party members, for friends: a duel is a battle without it.
fn on_can_use_auto_battle(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if ON.load(Ordering::Acquire) { Ret::eax(0) } else { ret }
}

fn on_get_battle_end_status(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !ON.load(Ordering::Acquire) || !e.is_main() {
        return ret;
    }
    let mut mem = e.mem();
    let turn = {
        let s = lock();
        if s.running { s.turn.actor } else { TURN_ACTOR.get(&mem).into() }
    };
    with(|r| r.end_status(&mut mem, ret.eax, turn)).map_or(ret, Ret::eax)
}

/// The window's lists are the party's and the monsters': the own team and the other, for the actor whose window it is.
fn on_ctrl_chr_num(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !ON.load(Ordering::Acquire) || !e.is_main() {
        return ret;
    }
    let mut mem = e.mem();
    let Ok(actor) = u32::try_from(mem.read::<i16>(WINDOW_ACTOR)) else { return ret };
    let Some(sides) = fought(e, |_| ()).and_then(|()| sides(actor)) else { return ret };
    let listed: Vec<u16> = LISTS
        .into_iter()
        .flat_map(|at| {
            let n = mem.read::<i32>(at).clamp(0, LISTED as i32) as usize;
            mem.read::<[u16; LISTED]>(at + 4).into_iter().take(n)
        })
        .collect();
    for (at, side) in LISTS.into_iter().zip(sides) {
        let mut entries = [0xffffu16; LISTED];
        let of_side = listed.iter().filter(|&&i| i < 32 && side >> i & 1 != 0);
        let n = entries.iter_mut().zip(of_side).map(|(to, &i)| *to = i).count();
        mem.write(at + 4, entries);
        mem.write(at, n as i32);
    }
    ret
}

/// The same for the masks of the actor who chooses: those the game listed, by team.
fn on_make_target_list_bit(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !ON.load(Ordering::Acquire) || !e.is_main() {
        return ret;
    }
    let mut mem = e.mem();
    let actor = mem.read::<u8>(COMMAND_ACTOR).into();
    let Some([own, other]) = fought(e, |_| ()).and_then(|()| sides(actor)) else { return ret };
    let [party, monsters]: [u32; 2] = mem.read(MASKS);
    let (own, other) = ((party | monsters) & own, (party | monsters) & other);
    mem.write(MASKS, [own, other, own | other]);
    Ret::eax(own.count_ones() + other.count_ones())
}

/// A command for a group is for a whole team: the game has groups for its monsters only.
fn on_make_target_group_bit(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if fought(e, |_| ()).is_none() || e.mem().read::<u16>(TARGET_MODE) != 1 {
        return ret;
    }
    let mut mem = e.mem();
    let [party, monsters]: [u32; 2] = mem.read(MASKS);
    let mut groups = [0u32; 28];
    (groups[0], groups[MONSTER_GROUPS]) = (party, monsters);
    mem.write(GROUPS, groups);
    ret
}

#[cfg(test)]
#[path = "duel_tests.rs"]
pub(super) mod tests;
