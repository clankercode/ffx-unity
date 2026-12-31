// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B606, mp-battle-drive).

//! Driving a battle: this game starts and plays a battle another game started, in the order the multiplayer
//! protocol asks for (`docs/multiplayer-battle-tap.md`, "Drive").
//!
//! **Start.** [`request`] takes a battle's [`Start`] and save block. At the next frame boundary [`begin`] writes
//! the block over the live one, has the game rebuild what it derives from a save, writes the block again (the
//! rebuild writes into it), forces the first strike and asks for the battle by its label. The seed goes in when
//! the game starts that battle (`MsBattleExe`), before the tap reads it.
//!
//! **Barrier.** The game's own hold (`g_BtlReadHold`) is armed again before every step of the load until [`go`],
//! so a battle waits at status 0x16, loaded and not begun. After Go, under ParityV1, the Start's seed is written
//! back right before the step that leaves 0x16: whatever the load drew is undone. [`hold`] does the same for the
//! battles this game starts itself.
//!
//! Its hooks are registered after the tap's, so they run before them. Nothing here acts unless the tap is armed
//! and a battle was asked for: each hook reads one atomic and calls `next`.

use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::{Arc, Mutex, MutexGuard, PoisonError};

use ffx_battle::actor::bridge::ms_get_chr;
use ffx_battle::battle_end::bridge::MESSAGE_WINDOW;
use ffx_battle::init::bridge::{SCENE_FIELD_INDEX, SCENE_GROUP_INDEX, SCENE_SLOT_INDEX};
use ffx_battle::process::bridge::LABEL_LOCK;
use ffx_battle::read::bridge::{DEBUG_READ_WAIT, READ_HOLD, READ_WAIT};
use ffx_battle::state::bridge::{EXE, SEP_TRANS, STATUS};
use ffx_bridge::Mem as _;
use ffx_host::arena::{Arena, ArenaRef};
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

use super::ai_stream::{self, AiStream}; // lane B612
use super::commands;
use super::duel; // lane mp-duel-six-actor-spike
use super::gate::{self, Gate};
use super::{
    ARMED, BATTLE_END_CALLBACK, BATTLE_EXE, BRND, FIRST_ATTACK_SET, FNV_OFFSET, RAND_FIXED, RND, RND2,
    RULE_HASH_NO_CUES, RULE_PARITY_V1, RULE_PARITY_V2, RULE_PVP, SAVE_BLOCK, SAVE_BLOCK_LEN, Start, fnv1a, lock, tell,
};
use crate::devboot::EI_ABM_PARA_GET;

/// `MsBattleLabelExe(scene, a, b)` (cdecl): asks for a battle by its label. It answers -1 whether it did or not;
/// `g_BtlExe` 2 says it did.
const LABEL_EXE: u32 = 0x0078_1c90;
/// `MsBtlReadManage()` (cdecl): one step of a battle's load.
const READ_MANAGE: u32 = 0x0078_3020;

/// A load at 0x16 waits for the hold, which each step counts down: at this value one step never drains it.
const HOLD: i32 = 2;
/// Two statuses of a load: the step that sets the party up, and the wait for the battle map, which leads to it.
const SETS_UP_PARTY: i8 = 0x0a;
const WAITS_FOR_MAP: i8 = 0x22;
/// An actor's byte that keeps a load at 0x16 while it is set.
const HIT_TERMINATE: u32 = 0x433;
/// `g_AtelBattleEndStatus`, and its bit that a lost battle is no game over. The end callback resets it.
const END_STATUS: u32 = 0x0132_6b48;
const NO_GAME_OVER: u32 = 0x200;

/// The block's config word, and its bits that say which sphere grid the save has: those follow the block.
const CONFIG: usize = 0x3d0c;
const GRID_KIND: u32 = 0xc000;
/// The names the player gave: 18 of 20 bytes.
const NAMES: std::ops::Range<usize> = 0x634c..0x634c + 18 * 20;

/// What a driven start keeps of the save that was live (`FFXU_BATTLE_KEEP_*`).
pub const KEEP_CONFIG: u32 = 1;
pub const KEEP_NAMES: u32 = 2;

/// The rule that a lost battle is no game over.
pub const RULE_NO_GAME_OVER: u8 = 0x40;
/// The rules this module can play by. The others change the battle itself (late members, pursuers, a full
/// party); [`RULE_PVP`] comes with a duel only ([`check_duel`]).
const RULES: u8 = RULE_PARITY_V1 | RULE_PARITY_V2 | RULE_NO_GAME_OVER | RULE_HASH_NO_CUES;

/// An event: a driven start that did not become a battle; `a` says why ([`Refusal`]).
pub const EVENT_REFUSED: u32 = 5;
/// An event: a held battle is loaded and waits for [`go`].
pub const EVENT_READY: u32 = 6;
/// An event: a held battle begins. `a`: FNV-1a 32 of the seed it begins with (the Start's `seed_digest` when it was
/// restored), `b`: 1 when it was restored, `c`: 1 when it began before Go (something else dropped the hold).
pub const EVENT_BEGAN: u32 = 7;
/// An event: this game asked to leave a battle that was held here ([`let_go`]). It is no shared battle any more.
pub const EVENT_ABANDONED: u32 = 10;

/// Why a start was refused (`FFXU_BATTLE_REFUSED_*`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u32)]
pub enum Refusal {
    NoGame = 1,
    Disarmed = 2,
    /// A wrong size, or a value the game cannot take.
    BadStart = 3,
    /// Rules this build cannot play by.
    Rules = 4,
    /// A battle runs, or the game already asked for one.
    InBattle = 5,
    /// The game takes no battle now (`0x0112ca2c`).
    Locked = 6,
    /// No field to start from: the title, a room change, a menu, a movie. Try again later.
    Busy = 7,
    /// Another driven start waits.
    Pending = 8,
    /// The game did not take the battle.
    Game = 9,
    /// Another battle, or a cancelled request, took its place.
    Replaced = 10,
    /// Lane B611: the player's own save block is not kept: borrow it first (`crate::save_borrow`).
    NotBorrowed = 11,
    /// Lane B611: the player is in a talk, a cutscene or an event's effect ([`begin_own`] only).
    NoControl = 12,
}

/// A battle by the three numbers `MsBattleExe` gets.
type Formation = (i16, i8, i8);

/// A battle the game has been asked for, until `MsBattleExe` takes it up.
struct Queued {
    /// Its request's ([`Asked::number`]).
    number: u64,
    /// A driven one's start; `None` for one of this game's own ([`begin_own`]).
    start: Option<Start>,
    formation: Formation,
    /// It is this duel.
    duel: Option<Box<duel::Run>>,
}

/// A battle that was accepted and whose boundary job has not run yet: its number, and whether it is driven.
#[derive(Clone, Copy)]
struct Asked {
    number: u64,
    driven: bool,
}

/// A battle this module holds or plays, from `MsBattleExe` to its end.
pub(super) struct Battle {
    start: Start,
    /// Another game's, not this one's own.
    driven: bool,
    /// Go was given; and what comes with it was done.
    go: bool,
    gone: bool,
    /// The barrier was told.
    ready: bool,
    /// It left the load.
    began: bool,
    /// The no-game-over bit was set here.
    bit_set: bool,
    /// The monsters' private random stream, from the seed's restore on (lane B612).
    pub(super) ai: Option<AiStream>,
}

impl Battle {
    fn new(start: Start, driven: bool, go: bool) -> Self {
        Self { start, driven, go, gone: false, ready: false, began: false, bit_set: false, ai: None }
    }

    fn rule(&self, rule: u8) -> bool {
        self.start.rules & u32::from(rule) != 0
    }
}

pub(super) struct Drive {
    /// This game's own battles are held too.
    hold: bool,
    asked: Option<Asked>,
    queued: Option<Queued>,
    /// Go came before the battle it is for.
    go: bool,
    pub(super) battle: Option<Battle>,
    pub(super) gate: Gate,
    /// The forced first strike as it was before ours, until the load has read ours.
    first_strike_was: Option<i8>,
    /// A duel the tap was disarmed under after the game had been asked for its stage: it never starts. Without its teams
    /// that would be a fight of the borrowed save's party against the stage's monster.
    off: Option<Formation>,
}

impl Drive {
    const IDLE: Self =
        Self { hold: false, asked: None, queued: None, go: false, battle: None, gate: Gate::NEW, first_strike_was: None, off: None };

    fn busy(&self) -> bool {
        self.hold
            || self.asked.is_some()
            || self.queued.is_some()
            || self.battle.is_some()
            || self.first_strike_was.is_some()
            || self.off.is_some()
            || self.gate.waits_for_window()
    }
}

static DRIVE: Mutex<Drive> = Mutex::new(Drive::IDLE);
/// [`Drive::busy`]: the one gate every hook reads first.
pub(super) static ACTIVE: AtomicBool = AtomicBool::new(false);

/// Never held while the game's code runs or the tap's lock is.
pub(super) fn drive() -> MutexGuard<'static, Drive> {
    DRIVE.lock().unwrap_or_else(PoisonError::into_inner)
}

/// Changes the state and sets the gate to match.
pub(super) fn change<R>(f: impl FnOnce(&mut Drive) -> R) -> R {
    let mut d = drive();
    let r = f(&mut d);
    ACTIVE.store(d.busy(), Ordering::Release);
    // one of this game's own counts from its start, if it is held then
    let sharing = d.asked.is_some_and(|a| a.driven)
        || d.queued.as_ref().is_some_and(|q| q.start.is_some())
        || d.battle.is_some();
    super::house::SHARING.store(sharing, Ordering::Release);
    r
}

/// Holds the battles this game starts itself from now on, or no longer. False while disarmed.
pub fn hold(on: bool) -> bool {
    let armed = ARMED.load(Ordering::Acquire);
    change(|d| d.hold = on && armed);
    armed
}

/// Lets the held battle begin; or, given early, the one that was asked for. False when there is none, or when it
/// was given already.
pub fn go() -> bool {
    change(|d| match &mut d.battle {
        Some(b) if !b.go => !std::mem::replace(&mut b.go, true),
        None if d.asked.is_some() || d.queued.is_some() => !std::mem::replace(&mut d.go, true),
        _ => false,
    })
}

/// This game asks to leave the battle it is in (before a load, the title or a developer save). One that is still held
/// could not be left: the game ends no battle that has not begun, and nobody else may ever say Go. So it is let go: the
/// sharing ends here, the hold drains, and the battle begins as the game's own, which the next ask then ends.
pub(super) fn let_go(update: u32) {
    if !ACTIVE.load(Ordering::Acquire) {
        return;
    }
    let held = change(|d| {
        let held = d.battle.take_if(|b| !b.go && !b.began).is_some();
        if held {
            d.gate.end();
        }
        held
    });
    if held {
        tell(|s| s.event(EVENT_ABANDONED, update, [0; 3]));
    }
}

/// The rules a battle of this game's own has beyond the armed ones: the host's story may let it be lost, and then
/// it is so for everyone.
pub(super) fn own_rules(mem: &impl ffx_bridge::Mem) -> u8 {
    let driven = drive().battle.as_ref().is_some_and(|b| b.driven);
    if !driven && mem.read::<u32>(END_STATUS) & NO_GAME_OVER != 0 { RULE_NO_GAME_OVER } else { 0 }
}

/// Whether a battle that starts now waits at the load barrier (lane B612).
pub(super) fn holds() -> bool {
    let d = drive();
    d.battle.is_some() || d.hold
}

/// The tap was disarmed: nothing is driven or held any more. A forced first strike is still put back, the game's
/// hold drains by itself, and a turn that waits gets the player's window.
pub(super) fn disarmed() {
    duel::disarmed();
    change(|d| {
        let off = d.queued.as_ref().filter(|q| q.duel.is_some()).map(|q| q.formation).or(d.off);
        *d = Drive { first_strike_was: d.first_strike_was, gate: d.gate.disarmed(), off, ..Drive::IDLE };
    });
}

/// The game stopped: its memory is gone.
pub(super) fn reset() {
    change(|d| *d = Drive::IDLE);
}

/// A start as the frontend gave it, checked, and the save block to play it on (`None`: the live one).
#[derive(Debug)]
pub struct Request {
    start: Start,
    block: Option<Box<[u8]>>,
    keep: u32,
    duel: Option<Box<duel::Setup>>,
}

/// Checks what can be checked without the game.
pub fn check(start: &Start, block: Option<&[u8]>, keep: u32) -> Result<Request, Refusal> {
    check_under(start, block, keep, RULES)
}

/// The same for a duel: its Start has the rule for one and is for the duels' stage, and its save block, which it always
/// has, is one its teams can load from. Without ParityV1 the seed is not put back at the barrier, and the two games part at
/// the first turn. Nobody strikes first, the stage's request has no encounter bytes, and the names are the block's: the
/// player's own would name the other team's characters.
pub fn check_duel(start: &Start, block: &[u8], keep: u32, duel: &duel::Setup) -> Result<Request, Refusal> {
    let r = check_under(start, Some(block), keep, RULES | RULE_PVP)?;
    let needs = u32::from(RULE_PVP | RULE_PARITY_V1);
    if start.rules & needs != needs {
        return Err(Refusal::Rules);
    }
    let plain = start.first_strike == -1 && start.encounter_a == 0 && start.encounter_b == 0;
    if start.scene != duel::STAGE || !plain || keep & KEEP_NAMES != 0 || !duel.fits(block) {
        return Err(Refusal::BadStart);
    }
    Ok(Request { duel: Some(Box::new(*duel)), ..r })
}

fn check_under(start: &Start, block: Option<&[u8]>, keep: u32, known: u8) -> Result<Request, Refusal> {
    let byte = |v: u32| v <= 0xff;
    if start.scene == 0
        || !(-1..=2).contains(&start.first_strike)
        || !byte(start.encounter_a)
        || !byte(start.encounter_b)
        || start.rand_fixed > 0xffff
        || keep > KEEP_CONFIG | KEEP_NAMES
        || block.is_some_and(|b| b.len() != SAVE_BLOCK_LEN)
    {
        return Err(Refusal::BadStart);
    }
    if start.rules & !u32::from(known) != 0 || ai_stream::lacks_v1(start.rules) {
        return Err(Refusal::Rules);
    }
    Ok(Request { start: *start, block: block.map(Into::into), keep, duel: None })
}

/// The starts accepted so far in this process. A job of an earlier one can still be on its way when the next is
/// accepted (disarmed and armed again in one frame): the number tells them apart.
static STARTS: AtomicU64 = AtomicU64::new(0);

type Job = Box<dyn FnOnce(&mut Exec) -> Result<String, String> + Send>;

/// Takes `r` for the next frame boundary; `queue` hands the job over. One at a time.
pub fn request(r: Request, queue: impl FnOnce(Job) -> bool) -> Result<(), Refusal> {
    hand_over(Wanted::Driven(Box::new(r)), queue)
}

/// Lane B611: a battle of this game's own by its label (`map << 16 | formation`), on the player's own save, at the next
/// frame boundary; `first_strike` as in a [`Start`], where -1 leaves it to the game. From its start on it is any battle
/// of this game's own: held under [`hold`], else played at once.
///
/// It is asked for on another player's doing, so the player here may be in the middle of anything: [`free`] says no then,
/// now and again right before the game is asked.
pub fn begin_own(
    arena: &Arc<Arena>,
    label: u32,
    first_strike: i32,
    queue: impl FnOnce(Job) -> bool,
) -> Result<(), Refusal> {
    if !ARMED.load(Ordering::Acquire) {
        return Err(Refusal::Disarmed);
    }
    let strike = i8::try_from(first_strike).ok().filter(|s| (-1..=2).contains(s)).ok_or(Refusal::BadStart)?;
    free(arena, label)?;
    hand_over(Wanted::Own(label, strike), queue)
}

/// What a boundary job starts: another game's battle, or one of this game's own by its label and first strike.
enum Wanted {
    Driven(Box<Request>),
    Own(u32, i8),
}

fn hand_over(wanted: Wanted, queue: impl FnOnce(Job) -> bool) -> Result<(), Refusal> {
    let number = STARTS.fetch_add(1, Ordering::Relaxed) + 1;
    let driven = matches!(wanted, Wanted::Driven(_));
    let is_duel = matches!(&wanted, Wanted::Driven(r) if r.duel.is_some());
    change(|d| {
        if !ARMED.load(Ordering::Acquire) {
            return Err(Refusal::Disarmed);
        }
        if d.asked.is_some() || d.queued.is_some() {
            return Err(Refusal::Pending);
        }
        d.asked = Some(Asked { number, driven });
        d.go = false;
        if is_duel {
            duel::asked(number);
        }
        Ok(())
    })?;
    let job = move |e: &mut Exec| match begin(e, wanted, number) {
        Ok(Some(scene)) => Ok(format!("battle drive: asked for {scene:#x}")),
        // whoever cancelled it has asked for another one: a refusal told now would be taken for that one's
        Ok(None) => Ok("battle drive: a cancelled start was dropped".into()),
        Err(why) => {
            duel::dropped(number);
            refused(e, why);
            Err(format!("battle drive refused: {why:?}"))
        }
    };
    if queue(Box::new(job)) {
        return Ok(());
    }
    change(|d| d.asked.take_if(|a| a.number == number));
    duel::dropped(number);
    Err(Refusal::NoGame)
}

fn refused(e: &Exec, why: Refusal) {
    let update = e.shared().clock.frame();
    tell(|s| s.event(EVENT_REFUSED, update, [why as u32, 0, 0]));
}

/// Whether the game can take a battle now.
fn ready(arena: &Arc<Arena>) -> Result<(), Refusal> {
    let mem = ArenaRef(arena);
    if STATUS.get(&mem) != 0 || EXE.get(&mem) != 0 {
        return Err(Refusal::InBattle);
    }
    if LABEL_LOCK.get(&mem) == 1 {
        return Err(Refusal::Locked);
    }
    let gate = crate::map_jump::read_gate(arena);
    let no_field = [0, crate::map_jump::TITLE_MAP, crate::map_jump::OPENING_MAP, crate::map_jump::ATTRACT_MAP];
    if no_field.contains(&gate.current_map) || gate.room_change || gate.menu_open || gate.paused_or_movie {
        return Err(Refusal::Busy);
    }
    Ok(())
}

/// Lane B611: whether a battle no step of the player's leads to may begin now: the game can take one, the player is free
/// to act, as for a mod's room jump (`map_jump::check_gate`), and the game's own tables have it.
fn free(arena: &Arc<Arena>, label: u32) -> Result<(), Refusal> {
    ready(arena)?;
    let gate = crate::map_jump::read_gate(arena);
    if gate.fade_active {
        return Err(Refusal::Busy);
    }
    if gate.dialog_open || gate.effect_active || !gate.has_script_context || !gate.field_control {
        return Err(Refusal::NoControl);
    }
    // another player's save is live: the battle it is there for comes first
    if borrowed() {
        return Err(Refusal::Pending);
    }
    // the game's own function takes an unknown one without a word
    if crate::encounters::has_label(arena, label) == Some(true) { Ok(()) } else { Err(Refusal::Game) }
}

fn borrowed() -> bool {
    #[cfg(test)]
    if let Some(lent) = tests::LENT.get() {
        return lent;
    }
    crate::save_borrow::borrowed()
}

/// Lane B611: whether the player's own save block is safe. Another game's battle is played on the host's block, and its
/// end writes into the live one, so none starts without a borrow, whoever asks and whatever block came with it. Looked at
/// here, on the game's thread, right before the first write: a borrow asked for just before the start has run by now, and
/// one that was refused has not.
fn kept() -> Result<(), Refusal> {
    #[cfg(test)]
    if let Some(lent) = tests::LENT.get() {
        return if lent { Ok(()) } else { Err(Refusal::NotBorrowed) };
    }
    if crate::save_borrow::lent() { Ok(()) } else { Err(Refusal::NotBorrowed) }
}

/// `block` with what `keep` names taken from `own`.
fn merge(own: &[u8], block: &[u8], keep: u32) -> Vec<u8> {
    let mut out = block.to_vec();
    if keep & KEEP_CONFIG != 0 {
        let word = |b: &[u8]| u32::from_le_bytes([b[CONFIG], b[CONFIG + 1], b[CONFIG + 2], b[CONFIG + 3]]);
        let config = word(own) & !GRID_KIND | word(block) & GRID_KIND;
        out[CONFIG..CONFIG + 4].copy_from_slice(&config.to_le_bytes());
    }
    if keep & KEEP_NAMES != 0 {
        out[NAMES].copy_from_slice(&own[NAMES]);
    }
    out
}

fn formation(mem: &impl ffx_bridge::Mem) -> Formation {
    let (group, slot) = (SCENE_GROUP_INDEX.get(mem), SCENE_SLOT_INDEX.get(mem));
    (SCENE_FIELD_INDEX.get(mem), group, slot)
}

/// The boundary job of start `number`: everything up to the game's own request for the battle. The label it asked for;
/// `None`, with nothing done, when another start has taken its place.
fn begin(e: &mut Exec, wanted: Wanted, number: u64) -> Result<Option<u32>, Refusal> {
    let asked = change(|d| match d.asked {
        Some(a) if a.number != number => None,
        now => {
            d.asked = None;
            Some(now.is_some())
        }
    });
    match asked {
        None => return Ok(None),
        // disarmed since: the request went with it
        Some(false) => return Err(Refusal::Disarmed),
        Some(true) if !ARMED.load(Ordering::Acquire) => return Err(Refusal::Disarmed),
        Some(true) => {}
    }
    let (label, start, (formation, was), duel) = match wanted {
        Wanted::Driven(r) => {
            ready(e.arena())?;
            kept()?;
            let (formation, was) = ask(e, &r)?;
            let duel = r.duel.zip(r.block).map(|(setup, block)| Box::new(duel::Run::new(*setup, &block)));
            (r.start.scene, Some(r.start), (formation, Some(was)), duel)
        }
        Wanted::Own(label, strike) => {
            free(e.arena(), label)?;
            (label, None, ask_own(e, label, strike)?, None)
        }
    };
    change(|d| {
        if let Some(was) = was {
            d.first_strike_was.get_or_insert(was);
        }
        d.queued = Some(Queued { number, start, formation, duel });
    });
    Ok(Some(label))
}

/// First strike and label, with a random battle's type (0, 0), as the desktop mod asks for a touched fiend's battle. The
/// strike as it was, when one was forced here. On a refusal the game's memory is as it was.
fn ask_own(e: &mut Exec, label: u32, strike: i8) -> Result<(Formation, Option<i8>), Refusal> {
    let was = (strike != -1).then(|| e.mem().read::<i8>(FIRST_ATTACK_SET));
    if was.is_some() {
        e.mem().write(FIRST_ATTACK_SET, strike);
    }
    let asked = e.call_cdecl(LABEL_EXE, &[label, 0, 0]);
    if asked.is_ok() && EXE.get(&e.mem()) == 2 {
        return Ok((formation(&e.mem()), was));
    }
    if let Some(was) = was {
        e.mem().write(FIRST_ATTACK_SET, was);
    }
    Err(Refusal::Game)
}

/// Block, rebuild, block again, first strike, label. On a refusal the game's memory is as it was.
fn ask(e: &mut Exec, r: &Request) -> Result<(Formation, i8), Refusal> {
    let mut own = vec![0u8; SAVE_BLOCK_LEN];
    e.mem().read_bytes(SAVE_BLOCK, &mut own);
    let block = r.block.as_ref().map_or_else(|| own.clone(), |b| merge(&own, b, r.keep));
    e.mem().write_bytes(SAVE_BLOCK, &block);
    // the caches the game keeps of a save's sphere grid and gear; it writes into the block too
    let rebuilt = e.call_cdecl(EI_ABM_PARA_GET, &[]);
    e.mem().write_bytes(SAVE_BLOCK, &block);
    if let Some(duel) = &r.duel {
        duel.write_abilities(&mut e.mem());
    }
    let was: i8 = e.mem().read(FIRST_ATTACK_SET);
    let asked = rebuilt.and_then(|_| {
        #[allow(clippy::cast_possible_truncation)] // `check`: -1..=2
        e.mem().write(FIRST_ATTACK_SET, r.start.first_strike as i8);
        e.call_cdecl(LABEL_EXE, &[r.start.scene, r.start.encounter_a, r.start.encounter_b])
    });
    // it answers -1 either way
    if asked.is_ok() && EXE.get(&e.mem()) == 2 {
        return Ok((formation(&e.mem()), was));
    }
    e.mem().write(FIRST_ATTACK_SET, was);
    e.mem().write_bytes(SAVE_BLOCK, &own);
    let rebuilt = e.call_cdecl(EI_ABM_PARA_GET, &[]);
    e.mem().write_bytes(SAVE_BLOCK, &own);
    if let Err(why) = rebuilt {
        // a call fails only as the run ends: nobody plays on with the stale records, and the refusal stands. Printed, not
        // a host note: only a run's first 400 of those are kept
        eprintln!("ffx battle drive: eiAbmParaGet on the own save after a refused start: {why}");
    }
    Err(Refusal::Game)
}

fn write_seed(e: &Exec, s: &Start) {
    let mut mem = e.mem();
    for (k, w) in (0u32..).zip(s.brnd) {
        mem.write(BRND + 4 * k, w);
    }
    mem.write(RND, s.rnd);
    mem.write(RND2, s.rnd2);
    #[allow(clippy::cast_possible_truncation)] // `check`: 16 bits
    mem.write(RAND_FIXED, s.rand_fixed as u16);
}

/// Registered after the tap's own hooks, so these run first.
pub(super) fn register(table: &mut Table) {
    gate::register(table);
    commands::register(table);
    super::house::register(table);
    ai_stream::register(table);
    assert!(table.chain(BATTLE_EXE, Link::Rust(on_battle_exe)));
    assert!(table.chain(READ_MANAGE, Link::Rust(on_read_manage)));
    assert!(table.chain(BATTLE_END_CALLBACK, Link::Rust(on_battle_end_callback)));
    assert!(table.chain(crate::hidden::ANIMATE, Link::Rust(on_animate)));
}

fn on_battle_exe(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ACTIVE.load(Ordering::Acquire) || !e.is_main() || args.arg(Conv::Cdecl, 0) != 0 {
        return next.call(e, args);
    }
    #[allow(clippy::cast_possible_truncation)] // the game passes them sign-extended
    let asked = (args.arg(Conv::Cdecl, 1) as i16, args.arg(Conv::Cdecl, 2) as i8, args.arg(Conv::Cdecl, 3) as i8);
    if change(|d| d.off.take()) == Some(asked) {
        // as for a formation without a file: nothing starts, and the request is gone (MsBattleExe clears it, not its caller)
        EXE.set(&mut e.mem(), 0);
        put_first_strike_back(e);
        return Ret::eax(0);
    }
    // the battle that ran, if one did, is freed by this one
    drop_battle(e);
    let Some(q) = change(|d| d.queued.take()) else { return own_battle(e, args, next, false) };
    if q.formation != asked {
        // the game starts a battle of its own instead
        change(|d| d.go = false);
        duel::dropped(q.number);
        put_first_strike_back(e);
        refused(e, Refusal::Replaced);
        return own_battle(e, args, next, false);
    }
    let Some(start) = q.start else {
        let go = change(|d| std::mem::take(&mut d.go));
        let ret = own_battle(e, args, next, go);
        if STATUS.get(&e.mem()) == 0 {
            // no file for it
            put_first_strike_back(e);
            refused(e, Refusal::Game);
        }
        return ret;
    };
    write_seed(e, &start);
    if let Some(run) = q.duel {
        duel::begin(e, *run, q.number);
    }
    change(|d| d.battle = Some(Battle::new(start, true, std::mem::take(&mut d.go))));
    // the tap hashes this battle under its own rules, and the ones after it under those it was armed with
    let (armed_rules, generation) = {
        let mut s = lock();
        #[allow(clippy::cast_possible_truncation)] // `check`: RULES
        let rules = std::mem::replace(&mut s.rules, start.rules as u8);
        (rules, s.generation)
    };
    let (ret, tapped) = tapped(e, args, next);
    {
        // armed anew meanwhile: those rules stay
        let mut s = lock();
        if s.generation == generation {
            s.rules = armed_rules;
        }
    }
    if tapped.is_some() {
        READ_HOLD.set(&mut e.mem(), HOLD);
    } else {
        // no file for it, or disarmed or armed anew while it started
        change(|d| d.battle = None);
        if STATUS.get(&e.mem()) == 0 {
            put_first_strike_back(e);
            duel::over(e);
        }
        refused(e, Refusal::Game);
    }
    ret
}

/// The game's function, and, when the tap follows the battle it started, that battle's start and the arm it was tapped
/// under (`State::generation`).
fn tapped(e: &mut Exec, args: &Args, next: Next) -> (Ret, Option<(Start, u64)>) {
    let before = lock().battles;
    let ret = next.call(e, args);
    let s = lock();
    let tapped = s.running && s.battles != before;
    (ret, tapped.then_some((s.start, s.generation)))
}

/// A battle this game starts itself. `go`: it was let go already, before it started.
fn own_battle(e: &mut Exec, args: &Args, next: Next, go: bool) -> Ret {
    let (ret, tapped) = tapped(e, args, next);
    #[cfg(test)]
    super::tests::meanwhile(super::tests::Moment::Tapped);
    let Some((start, generation)) = tapped else { return ret };
    let held = change(|d| {
        d.battle = d.hold.then(|| Battle::new(start, false, go));
        d.hold
    });
    // Lane B611: the hold may be a later arm's by now, said on another thread. That host never heard of this battle (its
    // start went with the disarm), and nobody would say Go. Looked at after the hold was read: a later one has bumped it.
    if held && lock().generation == generation {
        READ_HOLD.set(&mut e.mem(), HOLD);
    } else if held {
        change(|d| d.battle = None);
    }
    ret
}

/// Whether this step of the load leaves 0x16: what the game checks there (`MsBtlReadManage`), only read.
fn passes(mem: &impl ffx_bridge::Mem) -> bool {
    let waits = DEBUG_READ_WAIT.get(mem) != 0 && READ_WAIT.get(mem) != 0;
    STATUS.get(mem) == 0x16
        && !waits
        && READ_HOLD.get(mem) <= 1 // the step counts it down first
        && MESSAGE_WINDOW.get(mem) == 0
        && SEP_TRANS.get(mem) == 0
        && (0..0x1f).all(|i| mem.read::<u8>(ms_get_chr(mem, i).wrapping_add(HIT_TERMINATE)) == 0)
}

fn live_seed_digest(mem: &impl ffx_bridge::Mem) -> u32 {
    let mut s = Start { rnd: mem.read(RND), rnd2: mem.read(RND2), ..Start::default() };
    for (k, w) in (0u32..).zip(&mut s.brnd) {
        *w = mem.read(BRND + 4 * k);
    }
    s.rand_fixed = u32::from(mem.read::<u16>(RAND_FIXED));
    fnv1a(FNV_OFFSET, &s.seed_bytes())
}

/// What a step of the load does with a held battle before the game's own code.
#[derive(Default)]
struct Step {
    /// The Start to take the seed from, when this step begins the battle under ParityV1.
    seed: Option<Start>,
    /// The seed the battle begins with, if this step begins it.
    digest: u32,
}

fn before_step(e: &Exec) -> Option<Step> {
    let mut mem = e.mem();
    let status = STATUS.get(&mem);
    let mut d = drive();
    let b = d.battle.as_mut().filter(|b| !b.began && status > 1)?;
    if b.go && !std::mem::replace(&mut b.gone, true) {
        // the Start's word on a lost battle; a battle of this game's own keeps the bit its story gave it
        let word: u32 = mem.read(END_STATUS);
        // nobody's game is over with a duel
        if b.rule(RULE_NO_GAME_OVER) || b.rule(RULE_PVP) {
            b.bit_set = word & NO_GAME_OVER == 0;
            mem.write(END_STATUS, word | NO_GAME_OVER);
        } else if b.driven {
            mem.write(END_STATUS, word & !NO_GAME_OVER);
        }
    }
    // after Go a load that has not come to 0x16 yet must still stop there, or it runs past the seed
    if !b.go || b.rule(RULE_PARITY_V1) && status != 0x16 {
        READ_HOLD.set(&mut mem, HOLD);
    }
    let seed = (b.go && b.rule(RULE_PARITY_V1)).then_some(b.start);
    drop(d);
    if !passes(&mem) {
        return Some(Step::default());
    }
    if let Some(s) = &seed {
        write_seed(e, s);
        let ai = AiStream::begin(&mut mem, s.rules, s.brnd[2]);
        change(|d| d.battle.as_mut().map(|b| b.ai = ai));
    }
    Some(Step { seed, digest: live_seed_digest(&mem) })
}

fn after_step(e: &Exec, step: &Step) {
    let status = STATUS.get(&e.mem());
    let event = change(|d| {
        let b = d.battle.as_mut()?;
        if status == 1 && !std::mem::replace(&mut b.began, true) {
            let restored = u32::from(step.seed.is_some());
            return Some((EVENT_BEGAN, [step.digest, restored, u32::from(!b.go)]));
        }
        let ready = status == 0x16 && !b.go && !std::mem::replace(&mut b.ready, true);
        ready.then_some((EVENT_READY, [0; 3]))
    });
    if let Some((kind, abc)) = event {
        let update = e.shared().clock.frame();
        tell(|s| s.event(kind, update, abc));
    }
}

/// Whether a battle at `status` has taken the forced first strike over, so that the setting may be the player's again.
/// `MsBtlReadManage`'s step for [`SETS_UP_PARTY`] copies it into the battle's own first-attack byte and moves the
/// status on, in one go: every status that comes later in a battle's life has it, whatever its number.
fn strike_taken(status: i8) -> bool {
    match status {
        // no battle, or one that still loads its files
        i8::MIN..=0 | 3..=SETS_UP_PARTY => false,
        // the wait for the battle map: entered before the party is set up, though its number is the highest
        WAITS_FOR_MAP => false,
        // the rest of the load, the fight (1, 2) and its end
        _ => true,
    }
}

fn on_read_manage(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ACTIVE.load(Ordering::Acquire) || !e.is_main() {
        return next.call(e, args);
    }
    let step = before_step(e);
    let ret = next.call(e, args);
    if let Some(step) = step {
        after_step(e, &step);
    }
    if strike_taken(STATUS.get(&e.mem())) {
        put_first_strike_back(e);
    }
    ret
}

/// The battle is over: its no-game-over bit goes with it, if it was set here and is still the one set here.
fn drop_battle(e: &Exec) {
    let over = change(|d| {
        d.gate.end();
        d.battle.take()
    });
    if over.is_some_and(|b| b.bit_set) {
        let word: u32 = e.mem().read(END_STATUS);
        e.mem().write(END_STATUS, word & !NO_GAME_OVER);
    }
}

fn on_battle_end_callback(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if ACTIVE.load(Ordering::Acquire) && e.is_main() {
        // the game's function reset the word (but for a soft reset, 6), and a script may set it anew from here on
        if args.arg(Conv::Cdecl, 3) != 6 {
            change(|d| d.battle.as_mut().map(|b| b.bit_set = false));
        }
        drop_battle(e);
    }
    ret
}

/// The game forces the strike of every battle after it with what is left there.
fn put_first_strike_back(e: &Exec) {
    if let Some(was) = change(|d| d.first_strike_was.take()) {
        e.mem().write(FIRST_ATTACK_SET, was);
    }
}

/// The frame boundary: a request the game dropped (a room change cancels it) or a battle freed while it loaded.
fn on_animate(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if ACTIVE.load(Ordering::Acquire) && e.is_main() {
        let (status, exe, now) = {
            let mem = e.mem();
            (STATUS.get(&mem), EXE.get(&mem), formation(&mem))
        };
        let gone = change(|d| d.queued.take_if(|q| exe != 2 || q.formation != now)).map(|q| q.number);
        if let Some(number) = gone {
            duel::dropped(number);
            refused(e, Refusal::Replaced);
            change(|d| d.go = false);
        }
        change(|d| d.off.take_if(|off| exe != 2 || *off != now));
        if gone.is_some() || status == 0 && exe == 0 {
            put_first_strike_back(e);
        }
        if status == 0 {
            drop_battle(e);
        }
    }
    next.call(e, args)
}

#[cfg(test)]
pub(super) mod tests {
    use super::super::tests::{FIELDS, Moment, do_at, fresh, game, told};
    use super::super::{EVENT_START, arm, disarm, start_into};
    use super::*;
    use ffx_battle::process::bridge::MS_BATTLE_PROCESS_INPUT_CUE;
    use ffx_host::table::{Entry, Port};

    /// The game's side of a start, for [`game`]: a label the game has a formation for (map 0x46), one it does not.
    fn game_label_exe(e: &mut Exec, args: &Args) -> Ret {
        let scene = args.arg(Conv::Cdecl, 0);
        let mut mem = e.mem();
        if LABEL_LOCK.get(&mem) == 1 || STATUS.get(&mem) != 0 || ![0x46, duel::STAGE >> 16].contains(&(scene >> 16)) {
            return Ret::eax(u32::MAX);
        }
        SCENE_FIELD_INDEX.set(&mut mem, 6);
        SCENE_GROUP_INDEX.set(&mut mem, 0);
        SCENE_SLOT_INDEX.set(&mut mem, (scene & 0xf) as i8);
        mem.write(super::super::ENCOUNT_TYPE, args.arg(Conv::Cdecl, 1) as u8);
        mem.write(super::super::ENCOUNT_TYPE + 1, args.arg(Conv::Cdecl, 2) as u8);
        EXE.set(&mut mem, 2);
        Ret::eax(u32::MAX)
    }

    /// The rebuild writes into the block, and leaves a mark of the block it saw.
    const SEEN: u32 = FIELDS + 0x800;
    /// Set: the run ends in the rebuild that many calls from now.
    const ENDS_IN: u32 = FIELDS + 0xa00;
    fn game_para_get(e: &mut Exec, _: &Args) -> Ret {
        let mut mem = e.mem();
        let left: u8 = mem.read(ENDS_IN);
        mem.write(ENDS_IN, left.saturating_sub(1));
        if left == 1 {
            e.shared().stop_all(ffx_host::exec::Stop::Failed("planted".into(), 0));
        }
        let first: u32 = mem.read(SAVE_BLOCK + 0x100);
        mem.write(SEEN, first);
        mem.write(SAVE_BLOCK + 0x100, 0xffff_ffffu32);
        Ret::eax(0)
    }

    /// Set: every file is there at once, so one step runs a load from any status to 0x16, drawing on the way,
    /// and on to 1 when nothing holds it.
    const CACHED: u32 = FIELDS + 0x900;
    fn game_read_manage(e: &mut Exec, _: &Args) -> Ret {
        let mut mem = e.mem();
        let status = STATUS.get(&mem);
        if mem.read::<u8>(CACHED) == 0 || status == 0 || status == 1 {
            return Ret::eax(0);
        }
        if DEBUG_READ_WAIT.get(&mem) != 0 && READ_WAIT.get(&mem) != 0 {
            return Ret::eax(0);
        }
        if READ_HOLD.get(&mem) > 0 {
            let hold = READ_HOLD.get(&mem);
            READ_HOLD.set(&mut mem, hold - 1);
        }
        if status != 0x16 {
            mem.write(BRND + 4, 0x00d2_a3a1u32);
        }
        STATUS.set(&mut mem, 0x16);
        let loading = (0..0x1f).any(|i| mem.read::<u8>(ms_get_chr(&mem, i) + HIT_TERMINATE) != 0);
        if READ_HOLD.get(&mem) == 0 && MESSAGE_WINDOW.get(&mem) == 0 && SEP_TRANS.get(&mem) == 0 && !loading {
            // what the battle starts from
            let first: u32 = mem.read(BRND + 4);
            mem.write(SEEN + 4, first);
            STATUS.set(&mut mem, 1);
        }
        Ret::eax(0)
    }

    pub(in super::super) fn register_game(table: &mut Table) {
        for (at, name, port) in [
            (LABEL_EXE, "test_label_exe", game_label_exe as fn(&mut Exec, &Args) -> Ret),
            (EI_ABM_PARA_GET, "test_para_get", game_para_get),
            (READ_MANAGE, "test_read_manage", game_read_manage),
            (MS_BATTLE_PROCESS_INPUT_CUE, "test_input_cue", |_, _| Ret::eax(0)),
            (ffx_battle::input::bridge::MS_CHECK_AUTO_INPUT, "test_check_auto_input", |_, args| {
                Ret::eax(u32::from(args.arg(Conv::Cdecl, 0) >= 0x14))
            }),
        ] {
            table.register(at, Entry { name, conv: Conv::Cdecl, words: 4, port: Port::Exec(port) });
        }
    }

    fn host_start() -> Start {
        let mut s = Start { scene: 0x0046_0005, first_strike: 1, encounter_a: 7, encounter_b: 9, ..Start::default() };
        s.brnd.iter_mut().zip(5000..).for_each(|(w, n)| *w = n);
        (s.rnd, s.rnd2, s.rand_fixed, s.rules) = (0xaaaa_0001, 0xbbbb_0002, 0x1234, 0x81);
        s
    }

    fn host_block() -> Vec<u8> {
        (0..SAVE_BLOCK_LEN).map(|k| (k * 7 % 253) as u8).collect()
    }

    thread_local! {
        /// Stands in for the process's one borrow, which tests that run side by side would share. `None`: the real one.
        pub(super) static LENT: std::cell::Cell<Option<bool>> = const { std::cell::Cell::new(None) };
    }

    /// A game standing in room 0x46, its player's save block kept.
    pub(in super::super) fn in_field() -> Exec {
        LENT.set(Some(true));
        let e = game();
        e.mem().write(crate::map_jump::CURRENT_MAP, 0x46u32);
        e.mem().write(crate::map_jump::MENU_RESERVE, u32::MAX);
        e.mem().write(FIRST_ATTACK_SET, -1i8);
        e
    }

    fn ask_for(e: &mut Exec, s: &Start, block: &[u8], keep: u32) -> Result<(), Refusal> {
        let mut job = None;
        request(check(s, Some(block), keep)?, |j| {
            job = Some(j);
            true
        })?;
        let _ = job.unwrap()(e);
        Ok(())
    }

    fn live(e: &Exec) -> Vec<u8> {
        let mut out = vec![0; SAVE_BLOCK_LEN];
        e.mem().read_bytes(SAVE_BLOCK, &mut out);
        out
    }

    fn process(e: &mut Exec) {
        // MsBattleProcess: the read, then the battle asked for
        e.call_cdecl(READ_MANAGE, &[]).unwrap();
        if STATUS.get(&e.mem()) == 0 && EXE.get(&e.mem()) != 0 {
            let (f, g, s) = formation(&e.mem());
            e.call_cdecl(BATTLE_EXE, &[0, f as u32, g as u32, s as u32]).unwrap();
            EXE.set(&mut e.mem(), 0);
        }
    }

    #[test]
    fn a_driven_start_is_the_hosts_battle() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0));
        let (s, block, own) = (host_start(), host_block(), live(&e));
        ask_for(&mut e, &s, &block, KEEP_CONFIG | KEEP_NAMES).unwrap();
        // the host's block, the player's config and names, the host's grid kind
        let now = live(&e);
        let word = |b: &[u8]| u32::from_le_bytes(b[CONFIG..CONFIG + 4].try_into().unwrap());
        assert_eq!(word(&now), word(&own) & !0xc000 | word(&block) & 0xc000);
        assert_eq!(now[NAMES], own[NAMES]);
        let kept = |k: &usize| (CONFIG..CONFIG + 4).contains(k) || NAMES.contains(k);
        assert!((0..SAVE_BLOCK_LEN).filter(|k| !kept(k)).all(|k| now[k] == block[k]), "the rebuild's writes are gone");
        assert_eq!(e.mem().read::<u32>(SEEN).to_le_bytes(), block[0x100..0x104], "the rebuild saw the host's block");
        assert_eq!(e.mem().read::<i8>(FIRST_ATTACK_SET), 1);
        assert_eq!(request(check(&s, None, 0).unwrap(), |_| true), Err(Refusal::Pending));
        process(&mut e);
        // the tap saw the host's seed, not the one this game had, and hashes under the host's rules
        let mut captured = vec![0; SAVE_BLOCK_LEN];
        let t = start_into(Some(&mut captured)).unwrap();
        assert_eq!((t.brnd, t.rnd, t.rnd2, t.rand_fixed), (s.brnd, s.rnd, s.rnd2, s.rand_fixed));
        assert_eq!((t.encounter_a, t.encounter_b, t.rules), (7, 9, 0x81));
        assert!(captured == now);
        assert_eq!(lock().rules, 0, "the battles after it: as armed");
        // the strike goes back once the load has read it, and not before
        STATUS.set(&mut e.mem(), 0x0a);
        e.mem().write(FIRST_ATTACK_SET, 1i8);
        e.call_cdecl(READ_MANAGE, &[]).unwrap();
        assert_eq!(e.mem().read::<i8>(FIRST_ATTACK_SET), 1);
        STATUS.set(&mut e.mem(), 0x0b);
        e.call_cdecl(READ_MANAGE, &[]).unwrap();
        assert_eq!(e.mem().read::<i8>(FIRST_ATTACK_SET), -1);
        // over: nothing left to do
        STATUS.set(&mut e.mem(), 0);
        e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
        assert!(!ACTIVE.load(Ordering::Acquire));
    }

    #[test]
    fn the_forced_strike_goes_back_once_the_battle_has_it() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0));
        for status in 1..=0x22 {
            change(|d| d.first_strike_was = Some(-1));
            e.mem().write(FIRST_ATTACK_SET, 2i8);
            STATUS.set(&mut e.mem(), status);
            e.call_cdecl(READ_MANAGE, &[]).unwrap();
            let kept = (3..=0x0a).contains(&status) || status == 0x22;
            assert_eq!(e.mem().read::<i8>(FIRST_ATTACK_SET), if kept { 2 } else { -1 }, "status {status:#x}");
        }
        change(|d| *d = Drive::IDLE);
    }

    #[test]
    fn bad_starts_are_refused_before_the_game_hears_of_them() {
        let _one = fresh();
        let (s, block) = (host_start(), host_block());
        let bad = |f: &dyn Fn(&mut Start)| {
            let mut s = s;
            f(&mut s);
            check(&s, Some(&block), 0).unwrap_err()
        };
        assert_eq!(check(&s, Some(&block[1..]), 0).unwrap_err(), Refusal::BadStart);
        assert_eq!(check(&s, Some(&[]), 0).unwrap_err(), Refusal::BadStart);
        assert_eq!(check(&s, None, 4).unwrap_err(), Refusal::BadStart);
        assert_eq!(bad(&|s| s.scene = 0), Refusal::BadStart);
        assert_eq!(bad(&|s| s.first_strike = 3), Refusal::BadStart);
        assert_eq!(bad(&|s| s.encounter_a = 256), Refusal::BadStart);
        assert_eq!(bad(&|s| s.rand_fixed = 0x1_0000), Refusal::BadStart);
        for rules in [0x02, 0x82, 0x04, 0x08, 0x10, 0x20, 0x100] {
            assert_eq!(bad(&|s| s.rules = rules), Refusal::Rules, "{rules:#x}");
        }
        // disarmed: refused, and no job is handed over
        assert_eq!(request(check(&s, None, 0).unwrap(), |_| unreachable!()), Err(Refusal::Disarmed));
        // no game: the next request is not "pending" for it
        assert!(arm(0));
        for _ in 0..2 {
            assert_eq!(request(check(&s, None, 0).unwrap(), |_| false), Err(Refusal::NoGame));
        }
    }

    #[test]
    fn a_game_that_cannot_take_the_battle_keeps_its_save() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0));
        let (s, block, own) = (host_start(), host_block(), live(&e));
        let unknown = Start { scene: 0x0047_0006, ..s };
        let mut after = 0;
        let mut expect = |e: &mut Exec, s: &Start, why: Refusal| {
            ask_for(e, s, &block, 0).unwrap();
            let events = told(after);
            after += events.len() as u64;
            assert_eq!(events.iter().map(|t| (t.0, t.3[0])).collect::<Vec<_>>(), [(EVENT_REFUSED, why as u32)]);
            assert!(live(e) == own, "{why:?}: the live block changed");
            assert_eq!(e.mem().read::<i8>(FIRST_ATTACK_SET), -1, "{why:?}");
            assert!(!ACTIVE.load(Ordering::Acquire));
        };
        STATUS.set(&mut e.mem(), 1);
        expect(&mut e, &s, Refusal::InBattle);
        STATUS.set(&mut e.mem(), 0);
        EXE.set(&mut e.mem(), 1);
        expect(&mut e, &s, Refusal::InBattle);
        EXE.set(&mut e.mem(), 0);
        LABEL_LOCK.set(&mut e.mem(), 1);
        expect(&mut e, &s, Refusal::Locked);
        LABEL_LOCK.set(&mut e.mem(), 0);
        e.mem().write(crate::map_jump::CURRENT_MAP, crate::map_jump::TITLE_MAP);
        expect(&mut e, &s, Refusal::Busy);
        e.mem().write(crate::map_jump::CURRENT_MAP, 0x46u32);
        e.mem().write(crate::map_jump::MENU_ACTIVE_MASK, 1u32);
        expect(&mut e, &s, Refusal::Busy);
        e.mem().write(crate::map_jump::MENU_ACTIVE_MASK, 0u32);
        // MsBattleLabelExe answers -1 for this too: only g_BtlExe tells
        expect(&mut e, &unknown, Refusal::Game);
    }

    /// The rebuild for the player's own block fails only as the run ends: the block is the player's all the same, and
    /// who asked is told what the refusal was.
    #[test]
    fn a_refused_start_keeps_the_save_when_the_run_ends_in_its_rebuild() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0));
        let own = live(&e);
        e.mem().write(ENDS_IN, 2u8);
        ask_for(&mut e, &Start { scene: 0x0047_0006, ..host_start() }, &host_block(), 0).unwrap();
        assert!(e.call_cdecl(EI_ABM_PARA_GET, &[]).is_err(), "the run is over");
        assert!(live(&e) == own, "the live block changed");
        assert_eq!(e.mem().read::<i8>(FIRST_ATTACK_SET), -1);
        assert_eq!(told(0).iter().map(|t| (t.0, t.3[0])).collect::<Vec<_>>(), [(EVENT_REFUSED, Refusal::Game as u32)]);
    }

    /// Lane B611: with a block or on the live one, a start whose player's own block is not kept writes nothing.
    #[test]
    fn no_battle_starts_without_a_borrow() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0));
        let (s, block, own) = (host_start(), host_block(), live(&e));
        for (n, (lent, with)) in [(Some(false), true), (Some(false), false), (None, true), (None, false)].into_iter().enumerate() {
            // `None` asks the real borrow: no test of this process holds one but alone
            LENT.set(lent);
            let mut job = None;
            request(check(&s, with.then_some(&block), 0).unwrap(), |j| {
                job = Some(j);
                true
            })
            .unwrap();
            assert!(job.unwrap()(&mut e).unwrap_err().contains("NotBorrowed"), "{n}");
            assert_eq!(told(0).iter().map(|t| (t.0, t.3[0])).collect::<Vec<_>>(), vec![(EVENT_REFUSED, 11); n + 1]);
            assert!(live(&e) == own, "{n}: the live block changed");
            assert_eq!((EXE.get(&e.mem()), e.mem().read::<i8>(FIRST_ATTACK_SET)), (0, -1), "{n}");
            assert!(!ACTIVE.load(Ordering::Acquire), "{n}");
        }
        // kept: the same start is taken
        LENT.set(Some(true));
        ask_for(&mut e, &s, &block, 0).unwrap();
        assert_eq!(EXE.get(&e.mem()), 2);
    }

    #[test]
    fn a_start_the_game_dropped_or_replaced_is_told() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0));
        let (s, block) = (host_start(), host_block());
        // a room change cancels the request (MsBattleExeClear)
        ask_for(&mut e, &s, &block, 0).unwrap();
        e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
        assert_eq!(told(0), [], "it still waits");
        EXE.set(&mut e.mem(), 0);
        e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
        assert_eq!(told(0).iter().map(|t| (t.0, t.3[0])).collect::<Vec<_>>(), [(EVENT_REFUSED, 10)]);
        assert_eq!(e.mem().read::<i8>(FIRST_ATTACK_SET), -1);
        // the game starts another battle in its place: its own seed stays
        ask_for(&mut e, &s, &block, 0).unwrap();
        e.call_cdecl(BATTLE_EXE, &[0, 6, 0, 2]).unwrap();
        let kinds: Vec<_> = told(1).iter().map(|t| t.0).collect();
        assert_eq!(kinds, [EVENT_REFUSED, EVENT_START]);
        assert_ne!(start_into(None).unwrap().brnd, s.brnd);
        // the formation has no file: MsBattleExe returns with nothing started
        STATUS.set(&mut e.mem(), 0);
        EXE.set(&mut e.mem(), 0);
        e.mem().write(FIRST_ATTACK_SET, -1i8);
        ask_for(&mut e, &Start { scene: 0x0046_0009, ..s }, &block, 0).unwrap();
        process(&mut e);
        assert_eq!(told(3).iter().map(|t| (t.0, t.3[0])).collect::<Vec<_>>(), [(EVENT_REFUSED, 9)]);
        assert_eq!(e.mem().read::<i8>(FIRST_ATTACK_SET), -1);
        // disarmed between the ask and its job
        let mut job = None;
        request(check(&s, None, 0).unwrap(), |j| {
            job = Some(j);
            true
        })
        .unwrap();
        disarm();
        assert!(job.unwrap()(&mut e).unwrap_err().contains("Disarmed"));
        assert_eq!(EXE.get(&e.mem()), 0);
    }

    /// The host's battle asked for and brought up to its first load step, with every file cached.
    pub(in super::super) fn loading(e: &mut Exec, rules: u32) -> Start {
        let s = Start { rules, ..host_start() };
        e.mem().write(CACHED, 1u8);
        ffx_battle::actor::bridge::CHR_TOP.set(&mut e.mem(), FIELDS + 0x2_0000);
        ask_for(e, &s, &host_block(), 0).unwrap();
        process(e);
        s
    }

    pub(in super::super) fn steps(e: &mut Exec, n: u32) {
        (0..n).for_each(|_| assert_eq!(e.call_cdecl(READ_MANAGE, &[]).unwrap(), 0));
    }

    /// The events after `after` but for the start: (kind, a, b, c).
    pub(in super::super) fn kinds(after: u64) -> Vec<(u32, [u32; 3])> {
        told(after).iter().filter(|t| t.0 != EVENT_START).map(|t| (t.0, t.3)).collect()
    }

    /// The host's battle, begun.
    pub(in super::super) fn driven(e: &mut Exec) {
        loading(e, 0);
        assert!(go());
        steps(e, 3);
        assert_eq!(STATUS.get(&e.mem()), 1);
    }

    pub(in super::super) fn end_battle(e: &mut Exec) {
        STATUS.set(&mut e.mem(), 0);
        e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
    }

    #[test]
    fn a_held_battle_waits_for_go_and_starts_from_the_starts_seed() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0));
        assert!(!go(), "nothing to let go");
        let s = loading(&mut e, 0x01);
        let digest = super::super::fnv1a(super::super::FNV_OFFSET, &s.seed_bytes());
        steps(&mut e, 1);
        assert_eq!(STATUS.get(&e.mem()), 0x16, "the cached load did not run through");
        assert_eq!(kinds(0), [(EVENT_READY, [0; 3])]);
        steps(&mut e, 400);
        assert_eq!((STATUS.get(&e.mem()), kinds(0).len()), (0x16, 1), "held, and told once");
        assert_ne!(e.mem().read::<u32>(BRND + 4), s.brnd[1], "the load drew");
        assert!(go() && !go(), "once");
        // each thing the game waits for: no pass, whatever it draws meanwhile
        let actor = ms_get_chr(&e.mem(), 0x1e) + HIT_TERMINATE;
        for (at, on) in [(0x0112_c910u32, 1u8), (0x0113_618c, 1), (actor, 1)] {
            e.mem().write(at, on);
            steps(&mut e, 5);
            assert_eq!(STATUS.get(&e.mem()), 0x16, "{at:#x}");
            e.mem().write(BRND + 4, at);
            e.mem().write(at, 0u8);
            if at != actor {
                e.mem().write(actor, 1u8);
            }
        }
        DEBUG_READ_WAIT.set(&mut e.mem(), 1);
        READ_WAIT.set(&mut e.mem(), 1);
        steps(&mut e, 3);
        assert_eq!(STATUS.get(&e.mem()), 0x16);
        DEBUG_READ_WAIT.set(&mut e.mem(), 0);
        steps(&mut e, 1);
        assert_eq!((STATUS.get(&e.mem()), e.mem().read::<u32>(SEEN + 4)), (1, s.brnd[1]), "the pass");
        assert_eq!(kinds(1)[1..], [(EVENT_BEGAN, [digest, 1, 0])]);
        // the battle's own draws are its own
        e.mem().write(BRND + 4, 77u32);
        steps(&mut e, 3);
        assert_eq!((e.mem().read::<u32>(BRND + 4), kinds(0).len()), (77, 2));
    }

    #[test]
    fn a_held_battle_is_let_go_when_it_is_to_be_left() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0));
        let_go(9);
        loading(&mut e, 0x01);
        steps(&mut e, 100);
        assert_eq!((STATUS.get(&e.mem()), kinds(0).len()), (0x16, 1));
        let_go(10);
        let_go(11);
        steps(&mut e, 3);
        assert_eq!(STATUS.get(&e.mem()), 1, "the hold came back");
        assert_eq!(kinds(0), [(EVENT_READY, [0; 3]), (EVENT_ABANDONED, [0; 3])]);
        assert!(!go(), "nothing is held");
        assert_eq!(super::super::status().running, 1, "the tap goes on: it tells the end");
        // while the load has not come to the barrier
        end_battle(&mut e);
        e.mem().write(CACHED, 0u8);
        loading(&mut e, 0x01);
        e.mem().write(CACHED, 0u8);
        STATUS.set(&mut e.mem(), 0x0b);
        steps(&mut e, 1);
        let_go(20);
        e.mem().write(CACHED, 1u8);
        steps(&mut e, 3);
        assert_eq!(STATUS.get(&e.mem()), 1);
        // one that began is left as any battle is: nothing to do here
        end_battle(&mut e);
        driven(&mut e);
        let n = kinds(0).len();
        let_go(30);
        assert!(drive().battle.is_some());
        assert_eq!(kinds(0).len(), n);
    }

    #[test]
    fn a_developer_save_waits_until_the_battle_is_left() {
        use super::super::LeaveFirst::{GameOver, Go, Wait};
        use super::super::leave_first;
        use ffx_battle::battle_end::bridge::END_GAME_OVER;
        use ffx_battle::menu::bridge::END_FORCED;
        let _one = fresh();
        let mut e = in_field();
        let shared = std::sync::Arc::clone(e.shared());
        assert!(arm(0));
        assert_eq!(leave_first(&shared), Go, "no battle");
        loading(&mut e, 0x01);
        steps(&mut e, 100);
        assert_eq!(STATUS.get(&e.mem()), 0x16);
        assert_eq!(leave_first(&shared), Wait);
        steps(&mut e, 3);
        assert_eq!((STATUS.get(&e.mem()), kinds(0).last()), (1, Some(&(EVENT_ABANDONED, [0; 3]))));
        // it runs now, and is asked to end as an escape
        assert_eq!(leave_first(&shared), Wait);
        assert_eq!((STATUS.get(&e.mem()), END_FORCED.get(&e.mem())), (2, 3));
        // the party fell: until the game says it is a game over, the battle ends by itself
        END_FORCED.set(&mut e.mem(), 1);
        STATUS.set(&mut e.mem(), 0x18);
        assert_eq!(leave_first(&shared), Wait);
        // the Game Over screen ends when the player says so, and nothing here touches it
        END_GAME_OVER.set(&mut e.mem(), 1);
        for status in [0x19, 0x1e] {
            STATUS.set(&mut e.mem(), status);
            assert_eq!(leave_first(&shared), GameOver);
            assert_eq!((STATUS.get(&e.mem()), END_FORCED.get(&e.mem())), (status, 1));
        }
        end_battle(&mut e);
        STATUS.set(&mut e.mem(), 0);
        assert_eq!(leave_first(&shared), Go, "over, whatever the flag still says");
        END_GAME_OVER.set(&mut e.mem(), 0);
        // with the tap off nothing is changed
        disarm();
        STATUS.set(&mut e.mem(), 1);
        assert_eq!(leave_first(&shared), Go);
        assert_eq!(STATUS.get(&e.mem()), 1);
    }

    /// 0, 1 and 2 against 3, 4 and 5: the Start, the block and the teams.
    fn a_duel() -> (Start, Vec<u8>, duel::Setup) {
        let start = Start { scene: duel::STAGE, first_strike: -1, encounter_a: 0, encounter_b: 0, rules: 0x21, ..host_start() };
        (start, duel::tests::block([0, 1, 2], &[3, 4, 5, 6]), duel::tests::setup(&[0, 1, 2], &[3, 4, 5]))
    }

    #[test]
    fn a_duels_start_has_all_the_protocol_asks_for() {
        let (start, block, teams) = a_duel();
        let ask = |f: &dyn Fn(&mut Start), keep| {
            let mut s = start;
            f(&mut s);
            check_duel(&s, &block, keep, &teams).err()
        };
        for rules in [0x21, 0x23, 0xa1, 0xa3] {
            assert_eq!(ask(&|s| s.rules = rules, KEEP_CONFIG), None, "{rules:#x}");
        }
        // no duel, no ParityV1, one beside a rule that changes the party
        for rules in [0x01, 0x20, 0xa0, 0x22, 0x25, 0x29, 0x31, 0x121] {
            assert_eq!(ask(&|s| s.rules = rules, 0), Some(Refusal::Rules), "{rules:#x}");
        }
        for strike in 0..=2 {
            assert_eq!(ask(&|s| s.first_strike = strike, 0), Some(Refusal::BadStart), "strike {strike}");
        }
        assert_eq!(ask(&|s| s.encounter_a = 1, 0), Some(Refusal::BadStart));
        assert_eq!(ask(&|s| s.encounter_b = 1, 0), Some(Refusal::BadStart));
        assert_eq!(ask(&|s| s.scene += 1, 0), Some(Refusal::BadStart));
        assert_eq!(ask(&|_| {}, KEEP_NAMES), Some(Refusal::BadStart), "the names are both teams'");
        assert_eq!(ask(&|_| {}, KEEP_CONFIG | KEEP_NAMES), Some(Refusal::BadStart));
        let others = duel::tests::setup(&[3, 4, 5], &[0, 1, 2]);
        assert_eq!(check_duel(&start, &block, 0, &others).err(), Some(Refusal::BadStart));
    }

    /// Hands a duel over; its boundary job.
    fn ask_duel() -> Job {
        let (start, block, teams) = a_duel();
        let mut job = None;
        let taken = request(check_duel(&start, &block, 0, &teams).unwrap(), |j| {
            job = Some(j);
            true
        });
        assert_eq!(taken, Ok(()));
        job.unwrap()
    }

    #[test]
    fn a_duel_can_be_given_up_before_its_battle_starts() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0));
        let none = duel::Status { stage: 0, result: 0, forfeit: 3, hidden: 0 };
        assert!(!duel::forfeit(0), "there is none");
        // while it is asked for, and while the game has it queued
        for queued in [false, true] {
            let job = ask_duel();
            assert_eq!(duel::status(), none, "not the last duel's");
            assert!(!duel::forfeit(3));
            if !queued {
                assert!(duel::forfeit(1) && !duel::forfeit(0), "once");
            }
            job(&mut e).unwrap();
            if queued {
                assert!(duel::forfeit(1) && !duel::forfeit(2), "once");
            }
            assert_eq!(duel::status(), none);
            process(&mut e);
            assert_eq!(duel::status(), duel::Status { stage: 1, forfeit: 1, ..none });
            assert!(!duel::forfeit(0), "it is given up already");
            end_battle(&mut e);
            assert_eq!((duel::status().stage, duel::status().forfeit), (3, 1));
        }
        // the next one is another duel, and has nothing of the last
        ask_duel()(&mut e).unwrap();
        process(&mut e);
        assert_eq!(duel::status(), duel::Status { stage: 1, ..none });
        end_battle(&mut e);
        // one that came to nothing: refused at its boundary, dropped by the game, or disarmed
        let job = ask_duel();
        LABEL_LOCK.set(&mut e.mem(), 1);
        job(&mut e).unwrap_err();
        assert!(!duel::forfeit(0));
        LABEL_LOCK.set(&mut e.mem(), 0);
        ask_duel()(&mut e).unwrap();
        EXE.set(&mut e.mem(), 0);
        e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
        assert!(!duel::forfeit(0));
        let cancelled = ask_duel();
        disarm();
        assert!(!duel::forfeit(0));
        // disarmed once the game had been asked: its stage never starts, and the next battle does
        let (own, before) = (live(&e), lock().battles);
        assert!(arm(0));
        ask_duel()(&mut e).unwrap();
        disarm();
        assert!(ACTIVE.load(Ordering::Acquire));
        // (not `process`, which clears the request for whoever does not)
        let (f, g, s) = formation(&e.mem());
        assert_eq!(e.call_cdecl(BATTLE_EXE, &[0, f as u32, g as u32, s as u32]).unwrap(), 0);
        assert_eq!((STATUS.get(&e.mem()), EXE.get(&e.mem()), e.mem().read::<i8>(FIRST_ATTACK_SET)), (0, 0, -1));
        assert_eq!((duel::on(), lock().battles, duel::status()), (false, before, none));
        e.mem().write_bytes(SAVE_BLOCK, &own);
        e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
        assert!(!ACTIVE.load(Ordering::Acquire));
        e.call_cdecl(BATTLE_EXE, &[0, 6, 0, 2]).unwrap();
        assert_ne!(STATUS.get(&e.mem()), 0, "the player's own");
        end_battle(&mut e);
        // and its job, late, takes nothing from the one after it
        assert!(arm(0));
        let next = ask_duel();
        assert!(duel::forfeit(0));
        cancelled(&mut e).unwrap();
        next(&mut e).unwrap();
        process(&mut e);
        assert_eq!(duel::status(), duel::Status { stage: 1, forfeit: 0, ..none });
        end_battle(&mut e);
    }

    #[test]
    fn a_start_that_was_cancelled_never_runs_for_the_next_one() {
        let _one = fresh();
        let mut e = in_field();
        let (a, block, own) = (host_start(), host_block(), live(&e));
        let b = Start { rnd: 77, first_strike: 2, ..a };
        let other: Vec<u8> = block.iter().map(|x| x ^ 0x55).collect();
        let ask = |s: &Start, block: &[u8]| {
            let mut job = None;
            let taken = request(check(s, Some(block), 0).unwrap(), |j| {
                job = Some(j);
                true
            });
            assert_eq!(taken, Ok(()));
            job.unwrap()
        };
        assert!(arm(0));
        let first = ask(&a, &block);
        disarm();
        assert!(arm(0));
        let second = ask(&b, &other);
        assert!(first(&mut e).unwrap().contains("cancelled"));
        assert!(live(&e) == own, "a cancelled start wrote its block");
        assert_eq!((EXE.get(&e.mem()), told(0)), (0, vec![]));
        second(&mut e).unwrap();
        assert!(live(&e) == other);
        process(&mut e);
        assert_eq!(start_into(None).unwrap().rnd, 77);
        assert!(kinds(0).is_empty(), "{:?}", kinds(0));
    }

    #[test]
    fn go_before_the_barrier_never_skips_the_seed() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0));
        // before the game even took the battle up; with ParityV1 the load still stops at 0x16
        let s = Start { rules: 0x01, ..host_start() };
        e.mem().write(CACHED, 1u8);
        ffx_battle::actor::bridge::CHR_TOP.set(&mut e.mem(), FIELDS + 0x2_0000);
        ask_for(&mut e, &s, &host_block(), 0).unwrap();
        assert!(go());
        process(&mut e);
        steps(&mut e, 6);
        assert_eq!((STATUS.get(&e.mem()), e.mem().read::<u32>(SEEN + 4)), (1, s.brnd[1]));
        assert_eq!(kinds(0).iter().map(|k| (k.0, k.1[1], k.1[2])).collect::<Vec<_>>(), [(EVENT_BEGAN, 1, 0)]);
        // without it nothing is held after Go and nothing restored
        STATUS.set(&mut e.mem(), 0);
        e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
        loading(&mut e, 0);
        steps(&mut e, 5);
        assert_eq!(STATUS.get(&e.mem()), 0x16);
        assert!(go());
        steps(&mut e, 2);
        assert_eq!((STATUS.get(&e.mem()), e.mem().read::<u32>(SEEN + 4)), (1, 0x00d2_a3a1));
        assert_eq!(kinds(0).last().unwrap().1[1..], [0, 0]);
    }

    #[test]
    fn the_games_own_battle_is_held_only_when_asked() {
        let _one = fresh();
        let mut e = in_field();
        assert!(!hold(true), "disarmed");
        assert!(arm(0x01));
        e.mem().write(CACHED, 1u8);
        ffx_battle::actor::bridge::CHR_TOP.set(&mut e.mem(), FIELDS + 0x2_0000);
        let own = |e: &mut Exec| {
            STATUS.set(&mut e.mem(), 0);
            e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
            e.call_cdecl(BATTLE_EXE, &[0, 6, 0, 0]).unwrap();
            steps(e, 3);
            STATUS.get(&e.mem())
        };
        assert_eq!(own(&mut e), 1, "the player's battle, as ever");
        assert!(hold(true));
        assert_eq!(own(&mut e), 0x16);
        assert!(go());
        steps(&mut e, 2);
        let first = start_into(None).unwrap().brnd[1];
        assert_eq!((STATUS.get(&e.mem()), e.mem().read::<u32>(SEEN + 4)), (1, first), "the host restores too");
        // disarmed at the barrier: the battle goes on
        assert_eq!(own(&mut e), 0x16);
        disarm();
        steps(&mut e, 2);
        assert_eq!(STATUS.get(&e.mem()), 1);
        assert!(!ACTIVE.load(Ordering::Acquire));
        // no longer asked for
        assert!(arm(0) && hold(true) && hold(false));
        assert_eq!(own(&mut e), 1);
    }

    /// Lane B611: armed anew at the barrier (another role, other rules), as `SharedBattle.Arm` does it.
    #[test]
    fn a_held_battle_goes_on_when_the_tap_is_disarmed_and_armed_anew() {
        let _one = fresh();
        let mut e = in_field();
        e.mem().write(CACHED, 1u8);
        ffx_battle::actor::bridge::CHR_TOP.set(&mut e.mem(), FIELDS + 0x2_0000);
        let own = |e: &mut Exec| {
            STATUS.set(&mut e.mem(), 0);
            e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
            e.call_cdecl(BATTLE_EXE, &[0, 6, 0, 0]).unwrap();
            steps(e, 3);
            STATUS.get(&e.mem())
        };
        for (host, next) in [(false, 1), (true, 0x16)] {
            assert!(arm(0x01) && hold(true));
            assert_eq!(own(&mut e), 0x16);
            disarm();
            assert!(arm(0x81) && hold(host));
            steps(&mut e, 2);
            assert_eq!(STATUS.get(&e.mem()), 1, "the held one is the player's own");
            assert_eq!(own(&mut e), next, "the one after it: held for a host only");
            disarm();
        }
    }

    /// The player stands free in room 0x46, whose map has the formations 0, 4 and 9; no save is borrowed.
    fn free_to_act() -> Exec {
        let e = in_field();
        LENT.set(Some(false));
        crate::encounters::tests::put_table(&e);
        let mut mem = e.mem();
        mem.write(CONTROL, crate::map_jump::CTRL_CONTROL);
        mem.write(crate::map_jump::SCRIPT_CONTEXT, CONTROL);
        mem.write(crate::map_jump::MAGIC_HANDLE, -1i32);
        mem.write(crate::map_jump::MAGIC_PENDING, -1i32);
        mem.write(super::super::ENCOUNT_TYPE, 1u8);
        e
    }
    const CONTROL: u32 = FIELDS + 0xb00;
    /// Formation 4 of the map.
    const LABEL: u32 = 0x0046_0004;

    type Job = Box<dyn FnOnce(&mut Exec) -> Result<String, String> + Send>;

    fn ask_own(e: &Exec, label: u32, strike: i32) -> Result<Job, Refusal> {
        let mut job = None;
        begin_own(e.arena(), label, strike, |j| {
            job = Some(j);
            true
        })?;
        Ok(job.unwrap())
    }

    fn begin_now(e: &mut Exec, label: u32, strike: i32) {
        ask_own(e, label, strike).unwrap()(e).unwrap();
    }

    fn refusals(after: u64) -> Vec<u32> {
        told(after).iter().filter(|t| t.0 == EVENT_REFUSED).map(|t| t.3[0]).collect()
    }

    #[test]
    fn a_battle_begun_here_is_this_games_own_and_held_for_a_host() {
        let _one = fresh();
        let mut e = free_to_act();
        let own = live(&e);
        // a host's waits for Go and starts from its own seed; a guest's is its own affair and runs
        for (host, strike) in [(true, 1i8), (false, 2), (true, 2), (false, 1)] {
            crate::encounters::tests::put_table(&e);
            assert!(arm(0x03) && hold(host));
            e.mem().write(CACHED, 1u8);
            ffx_battle::actor::bridge::CHR_TOP.set(&mut e.mem(), FIELDS + 0x2_0000);
            begin_now(&mut e, LABEL, i32::from(strike));
            assert_eq!((EXE.get(&e.mem()), SCENE_SLOT_INDEX.get(&e.mem())), (2, 4));
            assert_eq!(e.mem().read::<u16>(super::super::ENCOUNT_TYPE), 0, "a random battle's type, not a story one's");
            assert_eq!(e.mem().read::<i8>(FIRST_ATTACK_SET), strike);
            assert!(live(&e) == own, "the player's own save is played on");
            let before = super::super::status().battle;
            process(&mut e);
            assert_eq!(super::super::status().battle, before + 1, "tapped");
            steps(&mut e, 3);
            assert_eq!(STATUS.get(&e.mem()), if host { 0x16 } else { 1 }, "host {host}");
            assert_eq!(e.mem().read::<i8>(FIRST_ATTACK_SET), -1, "the next battle is not forced");
            if host {
                assert!(go());
                steps(&mut e, 2);
                assert_eq!(STATUS.get(&e.mem()), 1);
            }
            end_battle(&mut e);
            e.mem().write_bytes(SAVE_BLOCK, &own);
            disarm();
        }
        assert_eq!(refusals(0), [0; 0]);
        assert!(!ACTIVE.load(Ordering::Acquire));
    }

    #[test]
    fn without_a_first_strike_the_games_own_word_stays() {
        let _one = fresh();
        let mut e = free_to_act();
        assert!(arm(0));
        for was in [-1i8, 1] {
            e.mem().write(FIRST_ATTACK_SET, was);
            begin_now(&mut e, LABEL, -1);
            assert_eq!((EXE.get(&e.mem()), e.mem().read::<i8>(FIRST_ATTACK_SET)), (2, was));
            EXE.set(&mut e.mem(), 0);
            e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
            assert_eq!(e.mem().read::<i8>(FIRST_ATTACK_SET), was);
        }
    }

    /// Each thing the player can be in the middle of, on the asking and again when the frame's boundary comes.
    #[test]
    fn no_battle_begins_while_the_player_is_in_the_middle_of_something() {
        use crate::map_jump as at;
        type Set = fn(&Exec, bool);
        let _one = fresh();
        let mut e = free_to_act();
        assert!(arm(0));
        let cases: [(&str, Refusal, Set); 14] = [
            ("a battle", Refusal::InBattle, |e, on| STATUS.set(&mut e.mem(), i8::from(on))),
            ("a battle asked for", Refusal::InBattle, |e, on| EXE.set(&mut e.mem(), i8::from(on))),
            ("the game's lock", Refusal::Locked, |e, on| LABEL_LOCK.set(&mut e.mem(), on.into())),
            ("the title", Refusal::Busy, |e, on| e.mem().write(at::CURRENT_MAP, if on { at::TITLE_MAP } else { 0x46 })),
            ("no room", Refusal::Busy, |e, on| e.mem().write(at::CURRENT_MAP, if on { 0 } else { 0x46u32 })),
            ("a menu", Refusal::Busy, |e, on| e.mem().write(at::MENU_ACTIVE_MASK, u32::from(on))),
            ("a menu asked for", Refusal::Busy, |e, on| e.mem().write(at::MENU_RESERVE, if on { 1 } else { u32::MAX })),
            ("a movie", Refusal::Busy, |e, on| e.mem().write(at::MOVIE_PLAYING, u32::from(on))),
            ("the game's pause", Refusal::Busy, |e, on| e.mem().write(at::PAUSE_ON, u32::from(on))),
            ("a room change", Refusal::Busy, |e, on| e.mem().write(at::JUMP_REQUEST, u32::from(on))),
            ("a screen fade", Refusal::Busy, |e, on| e.mem().write(at::FADE_ACTIVE, if on { at::FADE_SLOT_MASK } else { 0 })),
            ("a talk", Refusal::NoControl, |e, on| {
                e.mem().write(CONTROL + 0x100, 1i16);
                e.mem().write(CONTROL + 0x100 + at::TO_MSG_STATUS_OFF, 1i16);
                e.mem().write(at::TO_MSG_WINDOWS, if on { CONTROL + 0x100 } else { 0 });
            }),
            ("a cutscene", Refusal::NoControl, |e, on| e.mem().write(CONTROL, if on { 0 } else { at::CTRL_CONTROL })),
            ("an event's effect", Refusal::NoControl, |e, on| e.mem().write(at::MAGIC_HANDLE, if on { 3 } else { -1i32 })),
        ];
        // each case tells one refusal
        for (after, (what, why, set)) in (0u64..).zip(cases) {
            set(&e, true);
            assert_eq!(ask_own(&e, LABEL, 1).err(), Some(why), "{what}");
            assert!(!ACTIVE.load(Ordering::Acquire), "{what}: something waits");
            assert_eq!(refusals(after), [0; 0], "{what}: who asked was answered");
            set(&e, false);
            // free when it was asked for, and not any more when the boundary comes
            let job = ask_own(&e, LABEL, 1).unwrap();
            set(&e, true);
            assert!(job(&mut e).is_err(), "{what}");
            assert_eq!(refusals(after), [why as u32], "{what}");
            assert_eq!(e.mem().read::<i8>(FIRST_ATTACK_SET), -1, "{what}");
            assert!(!ACTIVE.load(Ordering::Acquire), "{what}");
            set(&e, false);
            assert_eq!(EXE.get(&e.mem()), 0, "{what}");
        }
        // and nothing was left behind that would stop the next one
        begin_now(&mut e, LABEL, 1);
        assert_eq!(EXE.get(&e.mem()), 2);
    }

    #[test]
    fn a_battle_begins_only_armed_known_and_one_at_a_time() {
        let _one = fresh();
        let mut e = free_to_act();
        assert_eq!(ask_own(&e, LABEL, -1).err(), Some(Refusal::Disarmed));
        assert!(arm(0));
        for strike in [-2, 3, i32::MIN] {
            assert_eq!(ask_own(&e, LABEL, strike).err(), Some(Refusal::BadStart), "{strike}");
        }
        // the test game's own function takes any label of map 0x46, so it is the table that is asked
        for label in [0, 4, 0x0046_0005, 0x0047_0004, 0x0046_0104, u32::MAX] {
            assert_eq!(ask_own(&e, label, -1).err(), Some(Refusal::Game), "{label:#x}");
        }
        // on another player's save the battle would be nobody's
        LENT.set(Some(true));
        assert_eq!(ask_own(&e, LABEL, -1).err(), Some(Refusal::Pending));
        LENT.set(Some(false));
        let first = ask_own(&e, LABEL, -1).unwrap();
        assert_eq!(ask_own(&e, LABEL, -1).err(), Some(Refusal::Pending));
        let s = host_start();
        assert_eq!(request(check(&s, None, 0).unwrap(), |_| unreachable!()), Err(Refusal::Pending));
        // disarmed and armed anew: what was asked for before that is dropped
        disarm();
        assert!(arm(0));
        assert!(first(&mut e).unwrap_err().contains("Disarmed"));
        assert_eq!((EXE.get(&e.mem()), refusals(0)), (0, vec![2]));
        // or, with another one asked for by then, without a word: it would be taken for that one's
        let second = ask_own(&e, LABEL, -1).unwrap();
        disarm();
        assert!(arm(0) && hold(true));
        let third = ask_own(&e, LABEL, 1).unwrap();
        second(&mut e).unwrap();
        assert_eq!((EXE.get(&e.mem()), refusals(1)), (0, vec![]));
        // let go before it even started: it waits for nobody
        assert!(go() && !go());
        third(&mut e).unwrap();
        e.mem().write(CACHED, 1u8);
        ffx_battle::actor::bridge::CHR_TOP.set(&mut e.mem(), FIELDS + 0x2_0000);
        process(&mut e);
        steps(&mut e, 4);
        assert_eq!(STATUS.get(&e.mem()), 1);
        end_battle(&mut e);
        crate::encounters::tests::put_table(&e);
        // the game is gone: the next one is not "pending" for it
        for _ in 0..2 {
            assert_eq!(begin_own(e.arena(), LABEL, -1, |_| false), Err(Refusal::NoGame));
        }
        // a driven start that waits stops it too
        assert_eq!(request(check(&s, None, 0).unwrap(), |_| true), Ok(()));
        assert_eq!(ask_own(&e, LABEL, -1).err(), Some(Refusal::Pending));
    }

    #[test]
    fn a_begun_battle_the_game_dropped_or_replaced_is_told() {
        let _one = fresh();
        let mut e = free_to_act();
        assert!(arm(0) && hold(true));
        // a room change takes the request back
        begin_now(&mut e, LABEL, 2);
        e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
        assert_eq!(refusals(0), [0; 0], "it still waits");
        EXE.set(&mut e.mem(), 0);
        e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
        assert_eq!((refusals(0), e.mem().read::<i8>(FIRST_ATTACK_SET)), (vec![10], -1));
        // the game starts another one in its place, with a strike of its own
        begin_now(&mut e, LABEL, 1);
        e.call_cdecl(BATTLE_EXE, &[0, 6, 0, 2]).unwrap();
        assert_eq!(refusals(1), [10]);
        assert_eq!(told(2).iter().map(|t| t.0).collect::<Vec<_>>(), [EVENT_START]);
        // it has no file for it
        end_battle(&mut e);
        EXE.set(&mut e.mem(), 0);
        e.mem().write(FIRST_ATTACK_SET, -1i8);
        crate::encounters::tests::put_table(&e);
        let n = told(0).len() as u64;
        begin_now(&mut e, 0x0046_0009, 1);
        process(&mut e);
        assert_eq!((refusals(n), e.mem().read::<i8>(FIRST_ATTACK_SET)), (vec![9], -1));
    }

    /// Lane B611, review 2: a host's whole next arm between the tap's start and the hold. The battle's Start went with the
    /// first arm, so nobody would ever say Go.
    #[test]
    fn a_battle_is_not_held_for_an_arm_that_came_after_its_start() {
        let _one = fresh();
        let mut e = in_field();
        e.mem().write(CACHED, 1u8);
        ffx_battle::actor::bridge::CHR_TOP.set(&mut e.mem(), FIELDS + 0x2_0000);
        assert!(arm(0x01) && hold(true));
        do_at(Moment::Tapped, || {
            disarm();
            assert!(arm(0x01) && hold(true));
        });
        e.call_cdecl(BATTLE_EXE, &[0, 6, 0, 0]).unwrap();
        assert!(drive().battle.is_none(), "held for nobody");
        steps(&mut e, 3);
        assert_eq!(STATUS.get(&e.mem()), 1, "the player's own");
        // the next one is the new arm's
        end_battle(&mut e);
        e.call_cdecl(BATTLE_EXE, &[0, 6, 0, 0]).unwrap();
        steps(&mut e, 3);
        assert_eq!(STATUS.get(&e.mem()), 0x16);
    }

    #[test]
    fn a_lost_battle_is_no_game_over_exactly_when_the_start_says_so() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0));
        const NONE: u32 = 0x0001_0001;
        for (rules, was, at_go) in [(0x40, NONE, NONE | 0x200), (0x40, NONE | 0x200, NONE | 0x200), (0, NONE | 0x200, NONE), (0, NONE, NONE)] {
            STATUS.set(&mut e.mem(), 0);
            e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
            e.mem().write(END_STATUS, was);
            loading(&mut e, rules);
            steps(&mut e, 3);
            assert_eq!(e.mem().read::<u32>(END_STATUS), was, "not before Go");
            assert_eq!(start_into(None).unwrap().rules, rules, "a driven battle's rules are the Start's");
            assert!(go());
            steps(&mut e, 1);
            assert_eq!(e.mem().read::<u32>(END_STATUS), at_go, "rules {rules:#x} was {was:#x}");
            steps(&mut e, 2);
            // freed with no end callback (a load): what was set here goes with it, a bit that was there stays
            STATUS.set(&mut e.mem(), 0);
            e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
            let left = if rules == 0x40 { was } else { at_go };
            assert_eq!(e.mem().read::<u32>(END_STATUS), left);
        }
        // the end callback resets the word itself; a bit the next script sets after it stays
        loading(&mut e, 0x40);
        assert!(go());
        steps(&mut e, 3);
        e.call_cdecl(super::super::BATTLE_END_CALLBACK, &[1, 0, 0, 1]).unwrap();
        e.mem().write(END_STATUS, NONE | 0x200);
        STATUS.set(&mut e.mem(), 0);
        e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
        assert_eq!(e.mem().read::<u32>(END_STATUS), NONE | 0x200);
        // the game's own battle keeps its own word, and its Start tells the others
        assert!(hold(true));
        e.call_cdecl(BATTLE_EXE, &[0, 6, 0, 0]).unwrap();
        assert_eq!(start_into(None).unwrap().rules, 0x40);
        assert!(go());
        steps(&mut e, 3);
        assert_eq!(e.mem().read::<u32>(END_STATUS), NONE | 0x200);
    }
}
