// SPDX-License-Identifier: MIT OR Apache-2.0
//! Lane B434 (evrae-summon-stuck): a bounded summoner approach.
//!
//! A summon (`ms_exchange_summon`, ffx-battle exchange.rs:657) makes the
//! summoner leave through `ms_exchange_chr`, which gives her battle place
//! kind 0xc (the summoner's spot, `MsGetSummonerPos`) and motion 3 with a wait
//! (`ms_set_motion(.., 3, wait 1, x 1, ..)`, exchange.rs:571: `+0xdf2` = 1).
//! For a party member that motion runs the battle's handler `i + 5` or 3 of
//! the battle file (record 1) or of the common battle script (record 0,
//! `system_01`). In `system_01` handler 3, motion 3 walks the summoner out
//! (`ChrMoveToTarget`) and then waits, one frame at a time, until
//! `GetTargetDist(1)` (`MsGetTargetDist(actor, 1, 0)`, `0x007a9a40`) is at
//! most 12; only after that wait does it start the summon effect and release
//! the command (`Native_7000_ActorClearDf2`). `MsBattleProcess_ChrDamage`
//! (damage_end.rs:524) does not end a command whose actor still holds
//! `+0xdf2`, so on a stage where the walk can never come within 12 of that
//! spot (the owner's Evrae fight on the airship deck, `hiku15`, where the
//! story never has Yuna) the battle waits forever: the summoner stands with
//! her move over, `+0xdf2` 1, the aeon never comes.
//!
//! The fix bounds that wait for every stage at once: [`stuck_rule`] tells,
//! from what `MsGetTargetDist` is asked and what the asker's record shows,
//! when an actor's walk has ended (move kind `+0x415` and adjust `+0x508`
//! back to 0), its command (`+0xdf0` 3) still holds `+0xdf2`, and the
//! distance it waits on has not shrunk for [`STUCK_UPDATES`] updates. From
//! then on `MsGetTargetDist` answers 0 for that actor and kind, so the
//! script's own tail runs: the summon effect, the release, the aeon. A walk
//! that arrives (every stage where a summon works) never meets the rule, so
//! normal summons are unchanged. Logged once per release.

use std::sync::{Mutex, PoisonError};

use ffx_battle::actor::bridge::{CHR_TOP, ms_get_chr};
use ffx_battle::state::bridge::STATUS;
use ffx_bridge::Mem;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `MsGetTargetDist(i, kind, flat)` (`0x007a9a40`, cdecl, float in ST0).
pub const MS_GET_TARGET_DIST: u32 = 0x007a_9a40;

/// Updates (game frames) a finished walk may wait on a distance that no
/// longer shrinks before the wait is ended: 2 s at the game's 30 updates a
/// second (a working summon arrives on the update its walk ends).
pub const STUCK_UPDATES: u32 = 60;

/// How much a distance must shrink between asks to count as progress.
const PROGRESS: f32 = 0.01;

/// Most updates between two asks of one wait. The script's wait asks every
/// game frame (`GetTargetDist > f0; WaitFrames(1)`), so a longer gap means
/// the asks belong to different waits: a one-shot ask (handler 3's pre-walk
/// `<= 1.5` check, handlers 7, 13, 15, 61), the next command, or a later
/// battle after a Load, flee or game over. A paused or minimized game enters
/// no frame boundaries, so it adds no gap.
const GAP: u32 = 4;

/// What the rule needs of the asking actor.
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Asker {
    /// `+0xdf0`: the command state (3 while its command runs).
    pub command: u8,
    /// `+0xdf2`: the motion-wait hold `MsBattleProcess_ChrDamage` waits on.
    pub hold: u8,
    /// `+0x415`: the move kind (0 once a move ends).
    pub mv: u8,
    /// `+0x508`: the move's adjust flag (0 once a move ends).
    pub adjust: u8,
}

impl Asker {
    /// A walk that ended while its command still holds the battle.
    #[must_use]
    pub fn walk_over_but_held(self) -> bool {
        self.command == 3 && self.hold != 0 && self.mv == 0 && self.adjust == 0
    }
}

/// One actor's wait on a distance.
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct Wait {
    /// The actor and kind asked about.
    pub actor: u32,
    pub kind: u32,
    /// The closest distance seen so far while the walk is over.
    pub best: f32,
    /// The frame `best` was last improved on.
    pub since: u32,
    /// Whether the wait was ended (and logged).
    pub released: bool,
    /// The frame of the last ask (the wait ends when asks stop, see [`GAP`]).
    pub last: u32,
}

/// What [`stuck_rule`] decides for one ask.
#[derive(Clone, Copy, Debug, PartialEq)]
pub enum Answer {
    /// The game's own distance.
    Game,
    /// End the wait: answer 0 (logging the first time).
    Release { first: bool, waited: u32, dist: f32 },
}

/// The rule for one `MsGetTargetDist(actor, kind, ..)` ask at frame `frame`
/// that the game answered `dist`. `wait` is this actor's tracked wait (reset
/// when the actor, kind or state changes, or when asks stop for more than
/// [`GAP`] updates, so nothing carries into another wait or battle). Pure:
/// tested below.
pub fn stuck_rule(wait: &mut Option<Wait>, actor: u32, kind: u32, asker: Asker, dist: f32, frame: u32) -> Answer {
    if !asker.walk_over_but_held() || !dist.is_finite() {
        *wait = None;
        return Answer::Game;
    }
    let w = match wait {
        Some(w) if w.actor == actor && w.kind == kind && frame.wrapping_sub(w.last) <= GAP => w,
        _ => wait.insert(Wait { actor, kind, best: dist, since: frame, released: false, last: frame }),
    };
    w.last = frame;
    if w.released {
        return Answer::Release { first: false, waited: frame.wrapping_sub(w.since), dist };
    }
    if dist < w.best - PROGRESS {
        w.best = dist;
        w.since = frame;
        return Answer::Game;
    }
    let waited = frame.wrapping_sub(w.since);
    if waited >= STUCK_UPDATES {
        w.released = true;
        return Answer::Release { first: true, waited, dist };
    }
    Answer::Game
}

/// The tracked wait (one at a time: one command runs at a time).
static WAIT: Mutex<Option<Wait>> = Mutex::new(None);

/// Reads actor `i`'s fields for [`stuck_rule`].
fn asker(mem: &impl Mem, i: u32) -> Asker {
    let a = ms_get_chr(mem, i);
    let b = |o: u32| mem.read::<u8>(a.wrapping_add(o));
    Asker { command: b(0xdf0), hold: b(0xdf2), mv: b(0x415), adjust: b(0x508) }
}

/// `--no-summon-wait`: the bound is off (the stuck battle of before the fix,
/// for checking the load's way out of it). Read once.
fn off() -> bool {
    static OFF: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *OFF.get_or_init(|| std::env::args_os().any(|a| a == "--no-summon-wait"))
}

/// Chains [`on_get_target_dist`] onto `MsGetTargetDist`.
pub fn register(table: &mut Table) {
    assert!(
        table.chain(MS_GET_TARGET_DIST, Link::Rust(on_get_target_dist)),
        "missing MsGetTargetDist port {MS_GET_TARGET_DIST:#x}"
    );
}

fn on_get_target_dist(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    let Some(st0) = ret.st0 else { return ret };
    let actor = args.stack.first().copied().unwrap_or(0xff) & 0xff;
    let kind = args.stack.get(1).copied().unwrap_or(0);
    // the battle's actors only, while a battle runs
    if actor >= 0x12 || !e.is_main() || off() {
        return ret;
    }
    let (state, frame) = {
        let mem = e.mem();
        if STATUS.get(&mem) == 0 || CHR_TOP.get(&mem) == 0 {
            return ret;
        }
        (asker(&mem, actor), e.shared().clock.frame())
    };
    #[allow(clippy::cast_possible_truncation)] // the original's f32 in ST0
    let dist = st0 as f32;
    let mut wait = WAIT.lock().unwrap_or_else(PoisonError::into_inner);
    match stuck_rule(&mut wait, actor, kind, state, dist, frame) {
        Answer::Game => ret,
        Answer::Release { first, waited, dist } => {
            if first {
                eprintln!(
                    "ffxu summon-wait: actor {actor:#x} walk ended {waited} frames ago {dist:.2} from its move-kind-{kind} spot \
                     with its command held (+0xdf2); the wait for it ends (lane B434)"
                );
            }
            Ret { st0: Some(0.0), ..ret }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const HELD: Asker = Asker { command: 3, hold: 1, mv: 0, adjust: 0 };

    #[test]
    fn a_walk_that_arrives_is_left_alone() {
        // the working summon (kami00): the distance shrinks every frame until the script's wait ends
        let mut w = None;
        let walking = Asker { mv: 0x81, adjust: 1, ..HELD };
        for (f, d) in [(0, 40.0), (1, 30.0), (2, 20.0)] {
            assert_eq!(stuck_rule(&mut w, 1, 1, walking, d, f), Answer::Game);
        }
        assert_eq!(stuck_rule(&mut w, 1, 1, HELD, 11.0, 3), Answer::Game);
        assert_eq!(w, Some(Wait { actor: 1, kind: 1, best: 11.0, since: 3, released: false, last: 3 }));
    }

    #[test]
    fn a_walk_that_ends_short_is_released_after_the_bound() {
        // Evrae (hiku15): the walk ends, the distance stays over 12, the command holds +0xdf2
        let mut w = None;
        for f in 0..STUCK_UPDATES {
            assert_eq!(stuck_rule(&mut w, 1, 1, HELD, 30.0, 100 + f), Answer::Game, "frame {f}");
        }
        assert_eq!(
            stuck_rule(&mut w, 1, 1, HELD, 30.0, 100 + STUCK_UPDATES),
            Answer::Release { first: true, waited: STUCK_UPDATES, dist: 30.0 }
        );
        // the wait's later asks keep the answer without logging again
        for f in 1..4 {
            let at = 100 + STUCK_UPDATES + f;
            assert!(matches!(stuck_rule(&mut w, 1, 1, HELD, 30.0, at), Answer::Release { first: false, .. }));
        }
    }

    #[test]
    fn progress_restarts_the_bound() {
        // asked every frame (as the script's wait does): shrinking at frame 59 restarts the bound there
        let mut w = None;
        for f in 0..STUCK_UPDATES - 1 {
            assert_eq!(stuck_rule(&mut w, 1, 1, HELD, 30.0, f), Answer::Game);
        }
        for f in STUCK_UPDATES - 1..2 * STUCK_UPDATES - 1 {
            assert_eq!(stuck_rule(&mut w, 1, 1, HELD, 25.0, f), Answer::Game, "frame {f}");
        }
        assert!(matches!(
            stuck_rule(&mut w, 1, 1, HELD, 25.0, 2 * STUCK_UPDATES - 1),
            Answer::Release { first: true, .. }
        ));
    }

    #[test]
    fn nothing_held_or_still_moving_is_never_released() {
        for state in [
            Asker { hold: 0, ..HELD },
            Asker { command: 0, ..HELD },
            Asker { command: 1, ..HELD },
            Asker { mv: 1, ..HELD },
            Asker { adjust: 1, ..HELD },
        ] {
            let mut w = None;
            for f in 0..3 * STUCK_UPDATES {
                assert_eq!(stuck_rule(&mut w, 1, 1, state, 30.0, f), Answer::Game, "{state:?}");
            }
            assert_eq!(w, None);
        }
    }

    #[test]
    fn another_actor_or_kind_starts_a_new_wait() {
        let mut w = None;
        for f in 0..STUCK_UPDATES - 1 {
            stuck_rule(&mut w, 1, 1, HELD, 30.0, f);
        }
        assert_eq!(stuck_rule(&mut w, 2, 1, HELD, 30.0, STUCK_UPDATES), Answer::Game);
        assert_eq!(stuck_rule(&mut w, 2, 4, HELD, 30.0, STUCK_UPDATES + 1), Answer::Game);
        assert_eq!(w.map(|w| (w.actor, w.kind, w.since)), Some((2, 4, STUCK_UPDATES + 1)));
    }

    #[test]
    fn asks_far_apart_are_not_one_wait() {
        // A script that asks once (system_01 handler 3's pre-walk `GetTargetDist(1) <= 1.5`,
        // the one-shot asks of handlers 7, 13, 15, 61) is not waiting: two such asks more than
        // the bound apart, from a held actor standing still, must both get the game's answer.
        let mut w = None;
        assert_eq!(stuck_rule(&mut w, 1, 1, HELD, 30.0, 0), Answer::Game);
        assert_eq!(stuck_rule(&mut w, 1, 1, HELD, 30.0, STUCK_UPDATES + 10), Answer::Game);
    }

    #[test]
    fn a_release_never_carries_into_a_later_wait() {
        // Evrae released, then the battle is left (Load, flee, game over) or the next summon
        // of the same actor starts: its first ask is the game's own, and its bound starts over.
        let mut w = None;
        for f in 0..=STUCK_UPDATES {
            stuck_rule(&mut w, 1, 1, HELD, 30.0, f);
        }
        assert!(matches!(w, Some(Wait { released: true, .. })));
        let later = 10 * STUCK_UPDATES;
        assert_eq!(stuck_rule(&mut w, 1, 1, HELD, 30.0, later), Answer::Game);
        for f in 1..STUCK_UPDATES {
            assert_eq!(stuck_rule(&mut w, 1, 1, HELD, 30.0, later + f), Answer::Game, "frame {f}");
        }
        assert!(matches!(stuck_rule(&mut w, 1, 1, HELD, 30.0, later + STUCK_UPDATES), Answer::Release { first: true, .. }));
    }

    #[test]
    fn the_hook_is_on_the_games_port() {
        let mut table = ffx_host::ports::table();
        register(&mut table);
        assert!(table.get(MS_GET_TARGET_DIST).is_some());
    }
}
