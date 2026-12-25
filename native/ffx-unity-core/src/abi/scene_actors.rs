// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane mp-scene-actors): the C ABI of `crate::scene_actors`.
//
// Header block: native/include/ffx_unity_core.h.

//! Field characters lent to a mod, and the hidden leader. 1 when done, 0 when refused (`ffxu_last_error` says why).
use std::time::Instant;

use super::with_game;
use crate::game::Game;
use crate::scene_actors::{DESK, MAX_LENT, Pose, Row, Status};

fn answer(g: &mut Game, r: Result<(), String>) -> i32 {
    match r {
        Ok(()) => 1,
        Err(why) => i32::from(g.fail(&why)),
    }
}

const NOT_RUNNING: &str = "the game is not running";

/// Asks for the character `key` (its model's number) in `slot` of the room.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_scene_actor_borrow(g: *mut Game, slot: u32, key: u32) -> i32 {
    unsafe {
        with_game(g, |g| {
            let r = match g.shared().filter(|_| g.running()) {
                Some(s) => DESK.borrow(s.arena(), slot, key, Instant::now()),
                None => Err(NOT_RUNNING.into()),
            };
            answer(g, r)
        })
    }
}

/// The pose a lent character has from the next world tick on.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_scene_actor_pose(g: *mut Game, pose: *const Pose) -> i32 {
    // SAFETY: the caller passes a readable ffxu_actor_pose or null.
    let Some(pose) = (unsafe { pose.as_ref() }).copied() else { return 0 };
    unsafe { with_game(g, |g| answer(g, DESK.pose(&pose, Instant::now()))) }
}

/// Gives the character in `slot` back.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_scene_actor_release(g: *mut Game, slot: u32) -> i32 {
    unsafe { with_game(g, |g| answer(g, DESK.release(slot, Instant::now()))) }
}

/// Gives every character back, and with `leader` not 0 shows the leader too.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_scene_actors_release_all(g: *mut Game, leader: i32) -> i32 {
    unsafe {
        with_game(g, |_| {
            DESK.release_all(leader != 0, Instant::now());
            1
        })
    }
}

/// Hides the player's own character, or shows him again (never refused).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_scene_leader_hide(g: *mut Game, on: i32) -> i32 {
    unsafe {
        with_game(g, |g| {
            let r = match g.shared().filter(|_| g.running()) {
                Some(s) => DESK.hide_leader(s.arena(), on != 0, Instant::now()),
                None if on == 0 => Ok(()),
                None => Err(NOT_RUNNING.into()),
            };
            answer(g, r)
        })
    }
}

/// The frontend is there: without this or another call for 10 s everything goes back.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_scene_actors_beat(g: *mut Game) -> i32 {
    unsafe {
        with_game(g, |_| {
            DESK.beat(Instant::now());
            i32::from(DESK.active())
        })
    }
}

/// Where things stand, and up to `max` lent characters into `rows` (may be null with `max` 0). 1 when written.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_scene_actors_state(g: *mut Game, out: *mut Status, rows: *mut Row, max: u32) -> i32 {
    if out.is_null() || (rows.is_null() && max != 0) {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            let n = (max as usize).min(MAX_LENT);
            // SAFETY: the caller passes room for `max` rows.
            let rows: &mut [Row] = if n == 0 { &mut [] } else { std::slice::from_raw_parts_mut(rows, n) };
            out.write(DESK.status(rows));
            1
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ptr;

    #[test]
    fn without_a_game_nothing_is_lent_and_nothing_written() {
        assert_eq!((size_of::<Pose>(), size_of::<Row>(), size_of::<Status>()), (48, 12, 16), "the header's structs");
        let g = ptr::null_mut();
        let (mut state, mut row) = (Status { count: 9, ..Status::default() }, Row::default());
        unsafe {
            assert_eq!(ffxu_scene_actor_borrow(g, 1, 0x2017), 0);
            assert_eq!(ffxu_scene_actor_pose(g, &Pose::default()), 0);
            assert_eq!(ffxu_scene_actor_pose(g, ptr::null()), 0);
            assert_eq!(ffxu_scene_actor_release(g, 1), 0);
            assert_eq!(ffxu_scene_actors_release_all(g, 1), 0);
            assert_eq!(ffxu_scene_leader_hide(g, 1), 0);
            assert_eq!(ffxu_scene_actors_beat(g), 0);
            assert_eq!(ffxu_scene_actors_state(g, &raw mut state, &raw mut row, 1), 0);
            assert_eq!(ffxu_scene_actors_state(g, ptr::null_mut(), ptr::null_mut(), 0), 0);
            assert_eq!(ffxu_scene_actors_state(g, &raw mut state, ptr::null_mut(), 1), 0);
        }
        assert_eq!(state.count, 9);
    }
}
