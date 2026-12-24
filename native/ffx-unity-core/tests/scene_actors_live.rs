// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane mp-scene-actors).

//! Lending, posing and giving back on the real game (`src/scene_actors.rs`): developer save 7 (Besaid's beach). A person of
//! the room is put beside the leader and plays the walk, the leader is hidden and seen again, a battle gives everything
//! back. One game per process, so the test runs its own binary again as the child that plays. Skipped without
//! `FFX_GAME_DIR`.

mod fast_paths_common;

use std::process::Command;

use fast_paths_common::{Booted, Game};

#[allow(unused_extern_crates)]
extern crate ffx_unity_core;

/// `ffxu_actor_pose` (native/include/ffx_unity_core.h).
#[repr(C)]
#[derive(Clone, Copy, Default)]
struct Pose {
    slot: u32,
    x: f32,
    y: f32,
    z: f32,
    yaw: f32,
    motion: u32,
    frame: i32,
    clip_start: i32,
    clip_end: i32,
    loops: i32,
    gait: f32,
    flags: u32,
}
const SHOW: u32 = 2;
const GAIT: u32 = 32;

#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
struct Row {
    slot: u32,
    key: u32,
    flags: u32,
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
struct State {
    count: u32,
    leader_hidden: u32,
    ended: u32,
    ends: u32,
}

unsafe extern "C" {
    fn ffxu_enable_dev_eval();
    fn ffxu_eval_read(g: *mut Game, addr: u32, buf: *mut u8, cap: u32) -> i32;
    fn ffxu_scene_actor_borrow(g: *mut Game, slot: u32, key: u32) -> i32;
    fn ffxu_scene_actor_pose(g: *mut Game, pose: *const Pose) -> i32;
    fn ffxu_scene_actor_release(g: *mut Game, slot: u32) -> i32;
    fn ffxu_scene_leader_hide(g: *mut Game, on: i32) -> i32;
    fn ffxu_scene_actors_beat(g: *mut Game) -> i32;
    fn ffxu_scene_actors_state(g: *mut Game, out: *mut State, rows: *mut Row, max: u32) -> i32;
}

const CHILD: &str = "FFXU_SCENE_ACTORS_CHILD";
const CHR_COUNT: u32 = 0x023c_44e0;
const CHR_ARRAY: u32 = 0x023c_44e4;
const PLAYER: u32 = 0x0130_0788;
const CHR_SIZE: u32 = 0x880;

fn read<const N: usize>(b: &Booted, at: u32) -> [u8; N] {
    let mut out = [0u8; N];
    let n = unsafe { ffxu_eval_read(b.g, at, out.as_mut_ptr(), u32::try_from(N).unwrap()) };
    assert_eq!(n, i32::try_from(N).unwrap(), "{at:#x}");
    out
}
fn word(b: &Booted, at: u32) -> u32 {
    u32::from_le_bytes(read(b, at))
}
fn place(b: &Booted, chr: u32) -> [f32; 3] {
    [0xc, 0x10, 0x14].map(|o| f32::from_bits(word(b, chr + o)))
}
fn far(a: [f32; 3], b: [f32; 3]) -> f32 {
    a.iter().zip(b).map(|(a, b)| (a - b).abs()).fold(0.0, f32::max)
}
/// Somebody of the room who stands by himself.
#[derive(Clone, Copy, Debug, PartialEq)]
struct Person {
    slot: u32,
    key: u32,
    chr: u32,
    at: [f32; 3],
    motion: u32,
    hidden: bool,
}
fn people(b: &Booted) -> Vec<Person> {
    let array = word(b, CHR_ARRAY);
    (0..word(b, CHR_COUNT).min(128))
        .map(|slot| (slot, array + slot * CHR_SIZE))
        .filter(|&(_, chr)| read::<1>(b, chr + 2)[0] != 0 && word(b, chr + 0x19c) == 0)
        .map(|(slot, chr)| Person {
            slot,
            key: u32::from(u16::from_le_bytes(read(b, chr))),
            chr,
            at: place(b, chr),
            motion: word(b, chr + 0x72c),
            hidden: read::<1>(b, chr + 0x180)[0] & 1 != 0,
        })
        .filter(|p| p.key >> 12 <= 2)
        .collect()
}
fn state(b: &Booted) -> (State, Row) {
    let (mut s, mut row) = (State::default(), Row::default());
    assert_eq!(unsafe { ffxu_scene_actors_state(b.g, &raw mut s, &raw mut row, 1) }, 1);
    (s, row)
}

#[test]
fn a_person_of_besaid_is_lent_posed_and_given_back() {
    let Some(dir) = fast_paths_common::game_dir("scene_actors_live") else { return };
    if std::env::var_os(CHILD).is_none() {
        let status = Command::new(std::env::current_exe().unwrap())
            .args(["--exact", "a_person_of_besaid_is_lent_posed_and_given_back", "--nocapture", "--test-threads=1"])
            .env(CHILD, "1")
            .status()
            .unwrap();
        assert!(status.success(), "{status}");
        return;
    }
    unsafe { ffxu_enable_dev_eval() };
    let b = Booted::boot(&dir, "scene-actors");
    assert!(b.devsave(7));
    assert!(b.wait(60, || word(&b, PLAYER) != 0), "the player walks");
    b.play(60, 30);

    let player = word(&b, PLAYER);
    // with nobody lent, over more updates than a loan below takes: who stays where he is, and what his script plays
    let mut still = people(&b);
    still.retain(|p| p.chr != player);
    let mut plays: Vec<Vec<u32>> = still.iter().map(|p| vec![p.motion]).collect();
    for _ in 0..200 {
        b.play(2, 5);
        for (p, plays) in still.iter().zip(&mut plays) {
            let motion = word(&b, p.chr + 0x72c);
            if !plays.contains(&motion) {
                plays.push(motion);
            }
        }
    }
    for (p, plays) in still.iter().zip(&plays) {
        eprintln!("alone: slot {} plays {plays:x?}", p.slot);
    }
    let now = people(&b);
    let stays = |p: &Person| now.iter().any(|n| (n.slot, n.key, n.at, n.hidden) == (p.slot, p.key, p.at, p.hidden));
    let still: Vec<_> = still.into_iter().zip(plays).filter(|(p, _)| stays(p)).collect();
    // one who waits unseen and never played anything, and one who stands there with a motion of his own
    let idle = still.iter().find(|(_, plays)| plays[..] == [0]).expect("somebody waits");
    let one = still.iter().find(|(p, plays)| p.key >> 12 != 0 && plays.len() == 1 && plays[0] != 0);
    // one whose script plays him several in turn: any of them may be the one it wants by then
    let several = still.iter().find(|(p, plays)| p.key >> 12 != 0 && plays.len() > 1);
    assert!(one.is_some() || several.is_some(), "somebody is on the beach");
    let mut pose = Pose::default();
    let mut person = idle.0;
    for (who, plays) in [Some(idle), one, several].into_iter().flatten() {
        person = *who;
        let Person { slot, key, chr, .. } = *who;
        let leader = place(&b, player);
        eprintln!("{who:x?}; the leader at {leader:?}");
        assert_eq!(unsafe { ffxu_scene_actor_borrow(b.g, slot, key + 1) }, 0, "another model");
        assert_eq!(unsafe { ffxu_scene_actor_borrow(b.g, slot, key) }, 1);
        let at = [leader[0] + 8.0, leader[1], leader[2] + 8.0];
        pose = Pose { slot, x: at[0], y: at[1], z: at[2], yaw: 1.0, gait: 12.0, flags: GAIT | SHOW, ..Pose::default() };
        for _ in 0..30 {
            assert_eq!(unsafe { ffxu_scene_actor_pose(b.g, &pose) }, 1);
            b.play(1, 5);
        }
        assert_eq!(state(&b).1, Row { slot, key, flags: 3 }, "held and posed");
        assert!(far(place(&b, chr), at) < 0.01, "{:?}", place(&b, chr));
        let walk = word(&b, chr + 0x72c);
        eprintln!("motion while it walks {walk:#x}");
        assert!(walk != 0 && !plays.contains(&walk), "{walk:#x}");

        assert_eq!(unsafe { ffxu_scene_leader_hide(b.g, 1) }, 1);
        b.play(10, 5);
        assert_eq!(read::<2>(&b, player + 0x180)[..], [1, 1]);
        assert_eq!(unsafe { ffxu_scene_leader_hide(b.g, 0) }, 1);
        assert_eq!(unsafe { ffxu_scene_actor_release(b.g, slot) }, 1);
        b.play(10, 5);
        assert_eq!(read::<1>(&b, player + 0x180)[0] & 1, 0);
        let back = people(&b).into_iter().find(|p| p.slot == slot).expect("still in the room");
        assert_eq!(back, Person { motion: back.motion, ..*who }, "home again, as seen as before");
        assert!(plays.contains(&back.motion), "with a motion of his script's: {:#x} of {plays:x?}", back.motion);
        assert_eq!(unsafe { ffxu_scene_actors_beat(b.g) }, 0, "idle again");
    }
    let Person { slot, key, .. } = person;

    // a battle takes everybody back by itself
    assert_eq!(unsafe { ffxu_scene_actor_borrow(b.g, slot, key) }, 1);
    assert_eq!(unsafe { ffxu_scene_actor_pose(b.g, &pose) }, 1);
    assert_eq!(unsafe { ffxu_scene_leader_hide(b.g, 1) }, 1);
    b.play(5, 5);
    assert!(b.battle(6));
    assert!(
        b.wait(9, || {
            unsafe { ffxu_scene_actors_beat(b.g) };
            state(&b).0.count == 0
        }),
        "{:?}",
        state(&b)
    );
    let s = state(&b).0;
    assert_eq!((s.leader_hidden, s.ends), (0, 1), "{s:?}");
    assert!([2, 3].contains(&s.ended), "a battle, or the control lost to it: {s:?}");
    b.stop();
}
