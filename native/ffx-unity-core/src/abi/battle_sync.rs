// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B603, mp-battle-tap): the C ABI of `crate::battle_sync`.
//
// Header block: native/include/ffx_unity_core.h.

//! The battle tap.
use super::with_game;
use crate::battle_sync::{
    self, COMMAND_BLOCK, Command, Duel, DuelStatus, EVENTS, Event, Refusal, SAVE_BLOCK_LEN, Start, Status,
};
use crate::game::Game;

/// Arms the tap (`on` not 0) for battles that start from now on, under the Start rules byte `rules`, or
/// disarms it. 1 when done; 0 without a game (arming only) or for rules the tap cannot hash.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_arm(g: *mut Game, on: i32, rules: u32) -> i32 {
    if on == 0 {
        battle_sync::disarm();
        return 1;
    }
    unsafe { with_game(g, |_| i32::from(battle_sync::arm(rules))) }
}

/// The newest tapped battle's start, and its save block when `block` is not null: both of the same
/// battle. 1 when written, 0 before the first (or without a game), -1 for a null `out` or a `block_cap`
/// under `SAVE_BLOCK_LEN`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_start(
    g: *mut Game,
    out: *mut Start,
    block: *mut u8,
    block_cap: u32,
) -> i32 {
    if out.is_null() || (!block.is_null() && (block_cap as usize) < SAVE_BLOCK_LEN) {
        return -1;
    }
    unsafe {
        with_game(g, |_| {
            // SAFETY: the caller passes at least `block_cap` (>= SAVE_BLOCK_LEN) writable bytes, or null.
            let block = (!block.is_null()).then(|| std::slice::from_raw_parts_mut(block, SAVE_BLOCK_LEN));
            let Some(start) = battle_sync::start_into(block) else { return 0 };
            out.write(start);
            1
        })
    }
}

/// Where the tap stands: armed, a tapped battle running, its newest accepted turn. 1 when written, 0
/// without a game or for a null `out`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_status(g: *mut Game, out: *mut Status) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            out.write(battle_sync::status());
            1
        })
    }
}

/// Copies up to `max` tapped events with `seq` after `after` into `out`, oldest first, without
/// allocating; `lost` (may be null) gets how many after `after` the ring no longer has. Returns the
/// events copied (0: none, or no game), -1 for a null `out`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_events(
    g: *mut Game,
    after: u64,
    out: *mut Event,
    max: u32,
    lost: *mut u64,
) -> i32 {
    if out.is_null() {
        return -1;
    }
    unsafe {
        with_game(g, |_| {
            let room = (max as usize).min(EVENTS);
            // SAFETY: the caller passes room for `max` events.
            let (n, gone) = battle_sync::events_into(after, std::slice::from_raw_parts_mut(out, room));
            if !lost.is_null() {
                lost.write(gone);
            }
            n as i32
        })
    }
}

/// Lane B606 (mp-battle-drive): starts the battle `start` describes, on the save block `block` (null: the live
/// one), at the next frame boundary. 0 when accepted, else why not (`FFXU_BATTLE_REFUSED_*`).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_drive_start(
    g: *mut Game,
    start: *const Start,
    block: *const u8,
    block_len: u32,
    keep: u32,
) -> i32 {
    let refused = |why: Refusal| why as i32;
    // the length before the bytes: a wrong one is never read
    if start.is_null() || (!block.is_null() && block_len as usize != SAVE_BLOCK_LEN) {
        return refused(Refusal::BadStart);
    }
    if g.is_null() {
        return refused(Refusal::NoGame);
    }
    unsafe {
        with_game(g, |g| {
            // SAFETY: the caller passes one readable `Start`, and `block_len` readable bytes or null.
            let block = (!block.is_null()).then(|| std::slice::from_raw_parts(block, SAVE_BLOCK_LEN));
            battle_sync::check_drive(&start.read(), block, keep)
                .and_then(|r| battle_sync::request_drive(r, |job| g.enqueue_boundary_job(job)))
                .map_or_else(refused, |()| 0)
        })
    }
}

/// Lane mp-duel-six-actor-spike: [`ffxu_battle_sync_drive_start`] for the duel `duel`, on a save block, which it needs.
/// 0 when accepted, else why not (`FFXU_BATTLE_REFUSED_*`).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_drive_duel(
    g: *mut Game,
    start: *const Start,
    duel: *const Duel,
    block: *const u8,
    block_len: u32,
    keep: u32,
) -> i32 {
    let refused = |why: Refusal| why as i32;
    // the length before the bytes: a wrong one is never read
    if start.is_null() || duel.is_null() || block.is_null() || block_len as usize != SAVE_BLOCK_LEN {
        return refused(Refusal::BadStart);
    }
    if g.is_null() {
        return refused(Refusal::NoGame);
    }
    unsafe {
        with_game(g, |g| {
            // SAFETY: the caller passes one readable `Start`, one readable `Duel` and `block_len` readable bytes.
            let block = std::slice::from_raw_parts(block, SAVE_BLOCK_LEN);
            battle_sync::check_duel(&start.read(), block, keep, &duel.read())
                .and_then(|r| battle_sync::request_drive(r, |job| g.enqueue_boundary_job(job)))
                .map_or_else(refused, |()| 0)
        })
    }
}

/// Lane mp-duel-six-actor-spike: where the running duel stands, else the last one. 1 when written, 0 without a game or
/// for a null `out`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_duel(g: *mut Game, out: *mut DuelStatus) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            out.write(battle_sync::duel_status());
            1
        })
    }
}

/// Lane mp-duel-six-actor-spike: ends the running duel, or the one that was accepted and has not started: `who` 0 or 1 is
/// the team that left it, 2 calls it off. 1 when taken, 0 without a duel, for another number or once it is decided.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_duel_forfeit(g: *mut Game, who: u32) -> i32 {
    unsafe { with_game(g, |_| i32::from(battle_sync::forfeit_duel(who))) }
}

/// Lane mp-duel-engine: the live save block into `save` (`FFXU_BATTLE_SYNC_BLOCK` bytes) and the tables a team is made
/// with into `tables` (`FFXU_DUEL_TABLES` bytes). 1 when written, 0 without a game, for a null pointer or another length.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_duel_facts(
    g: *mut Game,
    save: *mut u8,
    save_len: u32,
    tables: *mut u8,
    tables_len: u32,
) -> i32 {
    let sizes = save_len as usize == SAVE_BLOCK_LEN && tables_len as usize == battle_sync::DUEL_TABLES_LEN;
    if save.is_null() || tables.is_null() || !sizes {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared().filter(|_| g.running()) else { return 0 };
            let mem = crate::battle::Overlay::new(shared.arena());
            // SAFETY: the caller passes both blocks with the lengths looked at above.
            battle_sync::duel_save(&mem, &mut *save.cast::<[u8; SAVE_BLOCK_LEN]>());
            tables.cast::<[u8; battle_sync::DUEL_TABLES_LEN]>().write(battle_sync::duel_tables(&mem));
            1
        })
    }
}

/// Lane B611 (mp-battle-api): begins a battle of this game's own by its label, on the player's own save, at the next frame
/// boundary. 0 when accepted, else why not (`FFXU_BATTLE_REFUSED_*`).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_begin(g: *mut Game, label: u32, first_strike: i32) -> i32 {
    let begun = unsafe {
        with_game(g, |g| {
            let shared = g.shared().filter(|_| g.running())?;
            Some(battle_sync::begin_own(shared.arena(), label, first_strike, |job| g.enqueue_boundary_job(job)))
        })
    };
    // a null handle and a panic are `None` too, never the 0 of a battle that was asked for
    begun.unwrap_or(Err(Refusal::NoGame)).map_or_else(|why| why as i32, |()| 0)
}

/// Lane B606: holds the battles this game starts itself at the load barrier too (`on` not 0), or no longer. 1 when
/// done, 0 while disarmed or without a game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_hold(g: *mut Game, on: i32) -> i32 {
    unsafe { with_game(g, |_| i32::from(battle_sync::hold(on != 0))) }
}

/// Lane B606: lets the held battle begin, or the one asked for as soon as it is loaded. 1 when taken, 0 when there is
/// none or it was let go already.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_go(g: *mut Game) -> i32 {
    unsafe { with_game(g, |_| i32::from(battle_sync::go())) }
}

/// Lane B606: seats the 0x1C actor slots of shared battles, one owner byte (`FFXU_BATTLE_OWNER_*`) each. 1 when done, 0
/// (nothing changed) for a null `owners`, another count, an unknown owner, while disarmed or without a game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_seats(g: *mut Game, owners: *const u8, count: u32) -> i32 {
    if owners.is_null() || count as usize != battle_sync::SEATS {
        return 0;
    }
    // SAFETY: the caller passes `count` readable bytes.
    unsafe { with_game(g, |_| i32::from(battle_sync::seats(std::slice::from_raw_parts(owners, battle_sync::SEATS)))) }
}

/// Lane B606: queues a command for `actor`'s menu point `point` (from 1) in turn `turn` of the shared battle `battle`:
/// `block` (`block_len` exactly `COMMAND_BLOCK`) with `gil`, or for a null `block` the plain one. 0 when queued, else why
/// not (`FFXU_BATTLE_COMMAND_*`).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_submit(
    g: *mut Game,
    battle: u32,
    turn: u32,
    actor: u32,
    point: u32,
    block: *const u8,
    block_len: u32,
    gil: i32,
) -> i32 {
    // the length before the bytes: a wrong one is never read
    if !block.is_null() && block_len as usize != COMMAND_BLOCK {
        return battle_sync::Reject::Bad as i32;
    }
    if g.is_null() {
        return battle_sync::Reject::NoBattle as i32;
    }
    // SAFETY: the caller passes `block_len` readable bytes, or null.
    let block = (!block.is_null()).then(|| unsafe { block.cast::<[u8; COMMAND_BLOCK]>().read() });
    let submit = || battle_sync::submit(battle, turn, actor, point, block.as_ref(), gil);
    unsafe { with_game(g, |_| submit().map_or_else(|why| why as i32, |()| 0)) }
}

/// Lane B606: the command the event `seq` told. 1 when written, 0 when it is not kept any more, is no command's, for a
/// null `out` or without a game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_command(g: *mut Game, seq: u64, out: *mut Command) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            let Some(c) = battle_sync::command(seq) else { return 0 };
            out.write(c);
            1
        })
    }
}

/// Lane B611 (mp-battle-api): whether this game keeps the rules of a shared battle (×1, no pause, no Supercharge) from now
/// on, in every shared battle. 1 when done, 0 without a game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_enforce(g: *mut Game, on: i32) -> i32 {
    unsafe {
        with_game(g, |_| {
            battle_sync::enforce(on != 0);
            1
        })
    }
}

/// Lane B611 (mp-battle-api): the digest of the commands, items, monster moves and auto-abilities in the game's memory
/// ([`battle_sync::data_hash`]); 0 before the game has read them or without a game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_data_hash(g: *mut Game) -> u32 {
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared().filter(|_| g.running()) else { return 0 };
            battle_sync::data_hash(&crate::battle::Overlay::new(shared.arena()))
        })
    }
}

/// Lane B611 (mp-battle-api): the moves of the monster in slot `actor` with their targets, up to `cap` of them into
/// `out`. How many it has, -1 when no such monster fights, for a null `out` or without a game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_sync_fiend_moves(g: *mut Game, actor: u32, out: *mut battle_sync::FiendMove, cap: u32) -> i32 {
    if g.is_null() || out.is_null() {
        return -1;
    }
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared().filter(|_| g.running()) else { return -1 };
            let Some(all) = battle_sync::fiend_moves(&mut crate::battle::Overlay::new(shared.arena()), actor) else { return -1 };
            for (k, m) in all.iter().take(cap as usize).enumerate() {
                // SAFETY: the caller passes `cap` writable moves, and `k < cap`.
                out.add(k).write(*m);
            }
            all.len() as i32
        })
    }
}
