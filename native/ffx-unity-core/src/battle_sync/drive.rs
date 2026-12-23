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
//! Its hooks are registered after the tap's, so they run before them. Nothing here acts unless the tap is armed
//! and a battle was asked for: each hook reads one atomic and calls `next`.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, MutexGuard, PoisonError};

use ffx_battle::init::bridge::{SCENE_FIELD_INDEX, SCENE_GROUP_INDEX, SCENE_SLOT_INDEX};
use ffx_battle::process::bridge::LABEL_LOCK;
use ffx_battle::state::bridge::{EXE, STATUS};
use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

use super::{
    ARMED, BATTLE_EXE, BRND, FIRST_ATTACK_SET, RAND_FIXED, RND, RND2, RULE_HASH_NO_CUES, RULE_PARITY_V1, SAVE_BLOCK,
    SAVE_BLOCK_LEN, Start, lock,
};
use crate::devboot::EI_ABM_PARA_GET;

/// `MsBattleLabelExe(scene, a, b)` (cdecl): asks for a battle by its label. It answers -1 whether it did or not;
/// `g_BtlExe` 2 says it did.
const LABEL_EXE: u32 = 0x0078_1c90;
/// `MsBtlReadManage()` (cdecl): one step of a battle's load.
const READ_MANAGE: u32 = 0x0078_3020;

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
/// party, a duel) or need what this build does not have (`ParityV2`).
const RULES: u8 = RULE_PARITY_V1 | RULE_NO_GAME_OVER | RULE_HASH_NO_CUES;

/// An event: a driven start that did not become a battle; `a` says why ([`Refusal`]).
pub const EVENT_REFUSED: u32 = 5;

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
}

/// A battle by the three numbers `MsBattleExe` gets.
type Formation = (i16, i8, i8);

/// A driven start the game has been asked for, until `MsBattleExe` takes it up.
struct Queued {
    start: Start,
    formation: Formation,
}

struct Drive {
    /// A start was accepted and its boundary job has not run yet.
    asked: bool,
    queued: Option<Queued>,
    /// The forced first strike as it was before ours, until the load has read ours.
    first_strike_was: Option<i8>,
}

impl Drive {
    const IDLE: Self = Self { asked: false, queued: None, first_strike_was: None };

    fn busy(&self) -> bool {
        self.asked || self.queued.is_some() || self.first_strike_was.is_some()
    }
}

static DRIVE: Mutex<Drive> = Mutex::new(Drive::IDLE);
/// [`Drive::busy`]: the one gate every hook reads first.
static ACTIVE: AtomicBool = AtomicBool::new(false);

/// Never held while the game's code runs or the tap's lock is.
fn drive() -> MutexGuard<'static, Drive> {
    DRIVE.lock().unwrap_or_else(PoisonError::into_inner)
}

/// Changes the state and sets the gate to match.
fn change<R>(f: impl FnOnce(&mut Drive) -> R) -> R {
    let mut d = drive();
    let r = f(&mut d);
    ACTIVE.store(d.busy(), Ordering::Release);
    r
}

/// The tap was disarmed: nothing is driven any more. A forced first strike is still put back.
pub(super) fn disarmed() {
    change(|d| *d = Drive { first_strike_was: d.first_strike_was, ..Drive::IDLE });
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
}

/// Checks what can be checked without the game.
pub fn check(start: &Start, block: Option<&[u8]>, keep: u32) -> Result<Request, Refusal> {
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
    if start.rules & !u32::from(RULES) != 0 {
        return Err(Refusal::Rules);
    }
    Ok(Request { start: *start, block: block.map(Into::into), keep })
}

/// Takes `r` for the next frame boundary; `queue` hands the job over. One at a time.
pub fn request(
    r: Request,
    queue: impl FnOnce(Box<dyn FnOnce(&mut Exec) -> Result<String, String> + Send>) -> bool,
) -> Result<(), Refusal> {
    if !ARMED.load(Ordering::Acquire) {
        return Err(Refusal::Disarmed);
    }
    change(|d| {
        if d.asked || d.queued.is_some() {
            return Err(Refusal::Pending);
        }
        d.asked = true;
        Ok(())
    })?;
    let job = move |e: &mut Exec| match begin(e, r) {
        Ok(scene) => Ok(format!("battle drive: asked for {scene:#x}")),
        Err(why) => {
            refused(e, why);
            Err(format!("battle drive refused: {why:?}"))
        }
    };
    if queue(Box::new(job)) {
        return Ok(());
    }
    change(|d| d.asked = false);
    Err(Refusal::NoGame)
}

fn refused(e: &Exec, why: Refusal) {
    let update = e.shared().clock.frame();
    lock().event(EVENT_REFUSED, update, [why as u32, 0, 0]);
}

/// Whether the game can take a battle now.
fn ready(e: &Exec) -> Result<(), Refusal> {
    let mem = e.mem();
    if STATUS.get(&mem) != 0 || EXE.get(&mem) != 0 {
        return Err(Refusal::InBattle);
    }
    if LABEL_LOCK.get(&mem) == 1 {
        return Err(Refusal::Locked);
    }
    let gate = crate::map_jump::read_gate(e.arena());
    let no_field = [0, crate::map_jump::TITLE_MAP, crate::map_jump::OPENING_MAP, crate::map_jump::ATTRACT_MAP];
    if no_field.contains(&gate.current_map) || gate.room_change || gate.menu_open || gate.paused_or_movie {
        return Err(Refusal::Busy);
    }
    Ok(())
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

/// The boundary job: everything up to the game's own request for the battle. The label it asked for.
fn begin(e: &mut Exec, r: Request) -> Result<u32, Refusal> {
    // disarmed since: the request went with it
    if !std::mem::take(&mut drive().asked) || !ARMED.load(Ordering::Acquire) {
        change(|_| ());
        return Err(Refusal::Disarmed);
    }
    let done = ready(e).and_then(|()| ask(e, &r));
    change(|d| match done {
        Ok((formation, was)) => {
            d.first_strike_was.get_or_insert(was);
            d.queued = Some(Queued { start: r.start, formation });
            Ok(r.start.scene)
        }
        Err(why) => Err(why),
    })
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
    let _ = e.call_cdecl(EI_ABM_PARA_GET, &[]);
    e.mem().write_bytes(SAVE_BLOCK, &own);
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
    assert!(table.chain(BATTLE_EXE, Link::Rust(on_battle_exe)));
    assert!(table.chain(READ_MANAGE, Link::Rust(on_read_manage)));
    assert!(table.chain(crate::hidden::ANIMATE, Link::Rust(on_animate)));
}

fn on_battle_exe(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ACTIVE.load(Ordering::Acquire) || !e.is_main() || args.arg(Conv::Cdecl, 0) != 0 {
        return next.call(e, args);
    }
    let Some(q) = change(|d| d.queued.take()) else { return next.call(e, args) };
    #[allow(clippy::cast_possible_truncation)] // the game passes them sign-extended
    let asked = (args.arg(Conv::Cdecl, 1) as i16, args.arg(Conv::Cdecl, 2) as i8, args.arg(Conv::Cdecl, 3) as i8);
    if asked != q.formation {
        // the game starts a battle of its own instead
        put_first_strike_back(e);
        refused(e, Refusal::Replaced);
        return next.call(e, args);
    }
    write_seed(e, &q.start);
    // the tap hashes this battle under its own rules, and the ones after it under those it was armed with
    #[allow(clippy::cast_possible_truncation)] // `check`: RULES
    let (armed_rules, generation) = {
        let mut s = lock();
        (std::mem::replace(&mut s.rules, q.start.rules as u8), s.generation)
    };
    let ret = next.call(e, args);
    {
        // armed anew meanwhile: those rules stay
        let mut s = lock();
        if s.generation == generation {
            s.rules = armed_rules;
        }
    }
    if STATUS.get(&e.mem()) == 0 {
        put_first_strike_back(e);
        refused(e, Refusal::Game);
    }
    ret
}

fn on_read_manage(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if ACTIVE.load(Ordering::Acquire) && e.is_main() {
        // the load reads the forced strike once, at 0x0a; 0x22 is a map load before that
        let status = STATUS.get(&e.mem());
        if matches!(status, 1 | 2 | 0x0b..=0x21) {
            put_first_strike_back(e);
        }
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
        let gone = change(|d| d.queued.take_if(|q| exe != 2 || q.formation != now)).is_some();
        if gone {
            refused(e, Refusal::Replaced);
        }
        if gone || status == 0 && exe == 0 {
            put_first_strike_back(e);
        }
    }
    next.call(e, args)
}

#[cfg(test)]
pub(super) mod tests {
    use super::super::tests::{FIELDS, fresh, game, told};
    use super::super::{EVENT_START, arm, disarm, start_into};
    use super::*;
    use ffx_host::table::{Entry, Port};

    /// The game's side of a start, for [`game`]: a label the game has a formation for (map 0x46), one it does not.
    fn game_label_exe(e: &mut Exec, args: &Args) -> Ret {
        let scene = args.arg(Conv::Cdecl, 0);
        let mut mem = e.mem();
        if LABEL_LOCK.get(&mem) == 1 || STATUS.get(&mem) != 0 || scene >> 16 != 0x46 {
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
    fn game_para_get(e: &mut Exec, _: &Args) -> Ret {
        let mut mem = e.mem();
        let first: u32 = mem.read(SAVE_BLOCK + 0x100);
        mem.write(SEEN, first);
        mem.write(SAVE_BLOCK + 0x100, 0xffff_ffffu32);
        Ret::eax(0)
    }

    pub(in super::super) fn register_game(table: &mut Table) {
        for (at, name, port) in [
            (LABEL_EXE, "test_label_exe", game_label_exe as fn(&mut Exec, &Args) -> Ret),
            (EI_ABM_PARA_GET, "test_para_get", game_para_get),
            (READ_MANAGE, "test_read_manage", |_, _| Ret::eax(0)),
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

    /// A game standing in room 0x46.
    fn in_field() -> Exec {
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
        assert!(!ACTIVE.load(Ordering::Acquire), "nothing left to do");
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
        for rules in [0x02, 0x03, 0x04, 0x08, 0x10, 0x20, 0x100] {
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
}
