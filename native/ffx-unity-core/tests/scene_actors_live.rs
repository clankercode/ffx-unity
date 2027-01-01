// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane mp-scene-actors).

//! Lending, posing and giving back on the real game (`src/scene_actors.rs`). Developer save 7 (Besaid's beach): a person of
//! the room is put beside the leader and plays the walk, the leader is hidden and seen again, a battle gives everything
//! back; and the five people whose scripts wait for a motion's end (slots 2 to 6) walk frame by frame, play a part of the
//! walk for ever and once, and get their own motion back. Saves 8 (slot 8) and 26 (slot 3): two whose scripts play a part
//! of a motion for ever get that very part back. One game per process, so each test runs its own binary again as the child
//! that plays. Skipped without `FFX_GAME_DIR`.
//!
//! While somebody is lent the game runs update by update and is read only where it is parked: while the room's scripts run
//! the record has their own motion, and a read from this thread may come right then.

mod fast_paths_common;

use std::process::Command;
use std::time::{Duration, Instant};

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
const FRAME: u32 = 4;
const CLIP: u32 = 8;
const LOOPS: u32 = 16;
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
    fn ffxu_set_paused(g: *mut Game, on: i32) -> i32;
    fn ffxu_is_paused(g: *mut Game) -> i32;
    fn ffxu_step(g: *mut Game, updates: u32) -> i32;
}

const CHILD: &str = "FFXU_SCENE_ACTORS_CHILD";
const CHR_COUNT: u32 = 0x023c_44e0;
const CHR_ARRAY: u32 = 0x023c_44e4;
const PLAYER: u32 = 0x0130_0788;
const CTRL_WORK_0: u32 = 0x0132_5ba0;
/// The world ticks of the room's event so far: an update runs two of them where the game catches up.
const TICKS: u32 = CTRL_WORK_0 + 0x1f4;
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

/// The game parked between two updates, or running on.
fn park(b: &Booted, on: bool) {
    assert_eq!(unsafe { ffxu_set_paused(b.g, i32::from(on)) }, 1);
    assert!(b.wait(20, || unsafe { ffxu_is_paused(b.g) } == i32::from(on)), "parked: {on}");
}
/// `n` updates, one by one, parked before and after.
fn step(b: &Booted, n: usize) {
    for _ in 0..n {
        let from = b.update();
        assert_eq!(unsafe { ffxu_step(b.g, 1) }, 1);
        let until = Instant::now() + Duration::from_secs(20);
        while unsafe { ffxu_is_paused(b.g) } != 1 || b.update() <= from {
            assert!(b.running() && Instant::now() < until, "a step: {}", b.state());
            std::thread::sleep(Duration::from_micros(200));
        }
    }
}

/// What a character plays (`src/scene_actors.rs` has the offsets).
#[derive(Clone, Copy, Debug, PartialEq)]
struct Plays {
    motion: u32,
    /// The part of it, in frames: the first, and one past the last.
    from: f32,
    to: f32,
    loops: u16,
    /// A script that waits for its end goes on waiting.
    waits: bool,
    /// The frame that comes next, and the one that is seen.
    next: f32,
    seen: f32,
    tick: u32,
}
impl Plays {
    fn range(&self) -> (u32, f32, f32, u16) {
        (self.motion, self.from, self.to, self.loops)
    }
    /// The frame seen at the `ticks`-th world tick (from 1) when `first` is seen at the first of them.
    fn at(&self, first: f32, ticks: u32) -> f32 {
        let on = first - self.from + ticks as f32 - 1.0;
        let length = self.to - self.from;
        self.from + if self.loops == 1 { on.min(length - 1.0) } else { on.rem_euclid(length) }
    }
}
fn plays(b: &Booted, chr: u32) -> Plays {
    let tick = word(b, TICKS);
    let r: [u8; 0x40] = read(b, chr + 0x70c); // at once, or a tick may come between
    let word = |at: usize| i32::from_le_bytes(r[at - 0x70c..][..4].try_into().unwrap());
    Plays {
        motion: word(0x72c).cast_unsigned(),
        from: word(0x718) as f32 / 256.0,
        to: (word(0x71c) + 1) as f32 / 256.0,
        loops: u16::from_le_bytes([r[0x18], r[0x19]]),
        waits: r[0x2a] != 0,
        next: word(0x740) as f32 / 256.0,
        seen: word(0x744) as f32 / 256.0,
        tick,
    }
}
fn pose(b: &Booted, p: &Pose) {
    assert_eq!(unsafe { ffxu_scene_actor_pose(b.g, p) }, 1);
}
/// What `chr` plays at each of `updates` updates, `p` sent again for every one.
fn watch(b: &Booted, chr: u32, p: &Pose, updates: usize) -> Vec<Plays> {
    (0..updates)
        .map(|_| {
            pose(b, p);
            step(b, 1);
            plays(b, chr)
        })
        .collect()
}
/// One frame a world tick, `first` at the first one after `tick`, none left out and none twice; at the end round again, or
/// still on the last one when it plays once.
fn goes_on(what: &str, seen: &[Plays], first: f32, tick: u32) {
    for (i, p) in seen.iter().enumerate() {
        assert_eq!(p.seen, p.at(first, p.tick - tick), "{what}, update {i}: {p:x?} from {first} at tick {tick}");
    }
}
/// Whether this process is the child that plays the test `name`; else it was run as one.
fn child(name: &str) -> bool {
    if std::env::var(CHILD).is_ok_and(|v| v == name) {
        return true;
    }
    let status = Command::new(std::env::current_exe().unwrap())
        .args(["--exact", name, "--nocapture", "--test-threads=1"])
        .env(CHILD, name)
        .env("FFXU_VIRTUAL_CLOCK", "1")
        .status()
        .unwrap();
    assert!(status.success(), "{status}");
    false
}
fn load(b: &Booted, save: i64) -> u32 {
    assert!(b.devsave(save));
    let walks = || word(b, PLAYER) != 0 && read::<1>(b, CTRL_WORK_0)[0] & 3 == 3;
    assert!(b.wait(60, walks), "the player walks");
    b.play(90, 30);
    word(b, PLAYER)
}

#[test]
fn who_waits_for_a_motions_end_walks_on_and_gets_it_back() {
    let Some(dir) = fast_paths_common::game_dir("scene_actors_live") else { return };
    if !child("who_waits_for_a_motions_end_walks_on_and_gets_it_back") {
        return;
    }
    unsafe { ffxu_enable_dev_eval() };
    let b = Booted::boot(&dir, "scene-actors-walk");
    let player = load(&b, 7);
    let people: Vec<_> = people(&b).into_iter().filter(|p| (2..=6).contains(&p.slot)).collect();
    assert_eq!(people.len(), 5);
    park(&b, true);
    for Person { slot, key, chr, .. } in people {
        let leader = place(&b, player);
        let who = |what: &str| format!("slot {slot}, {what}");
        // until its script waits for a motion that has some way to go
        let mut own = plays(&b, chr);
        for _ in 0..900 {
            if own.waits && own.next + 40.0 < own.to {
                break;
            }
            step(&b, 1);
            own = plays(&b, chr);
        }
        assert!(own.waits && own.loops == 1, "{}: {own:x?}", who("its own"));
        assert_eq!(unsafe { ffxu_scene_actor_borrow(b.g, slot, key) }, 1);
        let at = Pose { slot, x: leader[0] + 8.0, y: leader[1], z: leader[2] + 8.0, yaw: 1.0, flags: SHOW, ..Pose::default() };

        // the walk: nothing breaks in, frame by frame, round after round
        let walk = Pose { gait: 12.0, flags: GAIT | SHOW, ..at };
        let tick = word(&b, TICKS);
        let seen = watch(&b, chr, &walk, 150);
        let (motion, length) = (seen[0].motion, seen[0].to);
        assert!(motion != own.motion && length > 20.0, "{}: {:x?}", who("walks"), seen[0]);
        assert!(seen.iter().all(|p| p.range() == (motion, 0.0, length, 0)), "{}: {seen:x?}", who("walks"));
        goes_on(&who("walks"), &seen, 0.0, tick);
        let ticks = seen[149].tick - tick;
        eprintln!("slot {slot} walks {motion:#x}: {ticks} ticks, frames 0 to {} one by one", length - 1.0);

        // a part of it, for ever
        let part = Pose { motion, clip_start: 5 * 256, clip_end: 16 * 256, flags: CLIP | SHOW, ..at };
        let tick = word(&b, TICKS);
        let seen = watch(&b, chr, &part, 60);
        assert!(seen.iter().all(|p| p.range() == (motion, 5.0, 16.0, 0)), "{}: {seen:x?}", who("5 to 16"));
        goes_on(&who("5 to 16"), &seen, 5.0, tick);

        // and once: it stands still on its last whole frame, however often it is posed again
        let once = Pose { clip_start: 8 * 256, clip_end: 12 * 256, loops: 1, flags: CLIP | LOOPS | SHOW, ..part };
        let tick = word(&b, TICKS);
        let seen = watch(&b, chr, &once, 60);
        assert!(seen.iter().all(|p| p.range() == (motion, 8.0, 12.0, 1)), "{}: {seen:x?}", who("8 to 12 once"));
        goes_on(&who("8 to 12 once"), &seen, 8.0, tick);
        assert!(seen[4..].iter().all(|p| p.seen == 11.0), "{}: {seen:x?}", who("8 to 12 once"));
        eprintln!("slot {slot} plays 5 to 16 for ever, and 8 to 12 once: it stands on frame 11 for 56 updates");

        // its script waited all along, and goes on from the very frame to the end: only then it starts the next
        assert_eq!(unsafe { ffxu_scene_actor_release(b.g, slot) }, 1);
        let tick = word(&b, TICKS);
        let left = (own.to - own.next) as u32;
        let mut seen = Vec::new();
        while word(&b, TICKS) - tick < left - 3 {
            step(&b, 1);
            seen.push(plays(&b, chr));
        }
        eprintln!("slot {slot} had {own:x?}, and has {:x?}", seen[0]);
        assert!(seen.iter().all(|p| (p.range(), p.waits) == (own.range(), true)), "{}: {seen:x?}", who("back"));
        goes_on(&who("back"), &seen, own.next, tick);
        let went_on = (0..120).any(|_| {
            step(&b, 1);
            let p = plays(&b, chr);
            p.range() != own.range() || p.seen < own.next
        });
        assert!(went_on, "{}: its script starts the next motion", who("the end"));
    }
    park(&b, false);
    b.stop();
}

#[test]
fn a_part_of_a_motion_comes_back_as_it_was() {
    let Some(dir) = fast_paths_common::game_dir("scene_actors_live") else { return };
    if !child("a_part_of_a_motion_comes_back_as_it_was") {
        return;
    }
    unsafe { ffxu_enable_dev_eval() };
    let b = Booted::boot(&dir, "scene-actors-part");
    for (save, slot, motion, from, to) in [(8, 8, 0x6002_1038, 29.0, 73.0), (26, 3, 0x6004_109d, 76.0, 126.0)] {
        let player = load(&b, save);
        let Person { key, chr, .. } = people(&b).into_iter().find(|p| p.slot == slot).expect("in the room");
        park(&b, true);
        let range = (motion, from, to, 0);
        assert_eq!(plays(&b, chr).range(), range, "save {save} slot {slot}, never lent");
        let leader = place(&b, player);
        let at = Pose { slot, x: leader[0] + 8.0, y: leader[1], z: leader[2] + 8.0, yaw: 1.0, flags: SHOW, ..Pose::default() };
        let middle = (from + to) / 2.0;
        let poses = [
            ("gait", Pose { gait: 12.0, flags: GAIT | SHOW, ..at }),
            ("frame", Pose { frame: middle as i32 * 256, flags: FRAME | SHOW, ..at }),
            ("rounds", Pose { loops: 1, flags: LOOPS | SHOW, ..at }),
            ("part", Pose { motion, clip_start: 0, clip_end: 10 * 256, flags: CLIP | SHOW, ..at }),
        ];
        for (name, p) in poses {
            let what = format!("save {save} slot {slot}, {name}");
            step(&b, 7);
            let own = plays(&b, chr);
            assert_eq!(unsafe { ffxu_scene_actor_borrow(b.g, slot, key) }, 1);
            let tick = word(&b, TICKS);
            let posed = watch(&b, chr, &p, 70);
            // it would have gone on by itself
            let free = |p: &Plays| own.at(own.next, p.tick - tick);
            assert!(posed.iter().any(|p| p.range() != range || p.seen != free(p)), "{what}: it was posed");
            assert_eq!(unsafe { ffxu_scene_actor_release(b.g, slot) }, 1);
            let tick = word(&b, TICKS);
            let mut seen = Vec::new();
            for _ in 0..90 {
                step(&b, 1);
                seen.push(plays(&b, chr));
            }
            eprintln!("{what}: had {own:x?}, and has {:x?}", seen[0]);
            assert_eq!(unsafe { ffxu_scene_actors_beat(b.g) }, 0, "{what}: idle again");
            assert!(seen.iter().all(|p| p.range() == range && p.waits == own.waits), "{what}: {seen:x?}");
            goes_on(&what, &seen, own.next, tick);
        }
        park(&b, false);
    }
    b.stop();
}

#[test]
fn a_person_of_besaid_is_lent_posed_and_given_back() {
    let Some(dir) = fast_paths_common::game_dir("scene_actors_live") else { return };
    if !child("a_person_of_besaid_is_lent_posed_and_given_back") {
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
    let mut last = Pose::default();
    let mut person = idle.0;
    park(&b, true);
    for (who, plays) in [Some(idle), one, several].into_iter().flatten() {
        person = *who;
        let Person { slot, key, chr, .. } = *who;
        let leader = place(&b, player);
        eprintln!("{who:x?}; the leader at {leader:?}");
        assert_eq!(unsafe { ffxu_scene_actor_borrow(b.g, slot, key + 1) }, 0, "another model");
        assert_eq!(unsafe { ffxu_scene_actor_borrow(b.g, slot, key) }, 1);
        let at = [leader[0] + 8.0, leader[1], leader[2] + 8.0];
        last = Pose { slot, x: at[0], y: at[1], z: at[2], yaw: 1.0, gait: 12.0, flags: GAIT | SHOW, ..Pose::default() };
        for _ in 0..30 {
            pose(&b, &last);
            step(&b, 1);
        }
        assert_eq!(state(&b).1, Row { slot, key, flags: 3 }, "held and posed");
        assert!(far(place(&b, chr), at) < 0.01, "{:?}", place(&b, chr));
        let walk = word(&b, chr + 0x72c);
        eprintln!("motion while it walks {walk:#x}");
        assert!(walk != 0 && !plays.contains(&walk), "{walk:#x}");

        assert_eq!(unsafe { ffxu_scene_leader_hide(b.g, 1) }, 1);
        step(&b, 10);
        assert_eq!(state(&b).0.leader_hidden, 3, "asked for, and it is only us who hide him");
        assert_eq!(read::<2>(&b, player + 0x180)[..], [1, 1]);
        assert_eq!(unsafe { ffxu_scene_leader_hide(b.g, 0) }, 1);
        assert_eq!(unsafe { ffxu_scene_actor_release(b.g, slot) }, 1);
        step(&b, 10);
        assert_eq!(read::<1>(&b, player + 0x180)[0] & 1, 0);
        let back = people(&b).into_iter().find(|p| p.slot == slot).expect("still in the room");
        assert_eq!(back, Person { motion: back.motion, ..*who }, "home again, as seen as before");
        assert!(plays.contains(&back.motion), "with a motion of his script's: {:#x} of {plays:x?}", back.motion);
        assert_eq!(unsafe { ffxu_scene_actors_beat(b.g) }, 0, "idle again");
    }
    park(&b, false);
    let Person { slot, key, .. } = person;

    // a battle takes everybody back by itself
    assert_eq!(unsafe { ffxu_scene_actor_borrow(b.g, slot, key) }, 1);
    pose(&b, &last);
    assert_eq!(unsafe { ffxu_scene_leader_hide(b.g, 1) }, 1);
    b.play(5, 5);
    assert!(b.battle(6));
    assert!(
        b.wait(9, || {
            unsafe { ffxu_scene_actors_beat(b.g) };
            // the count is 0 as the giving back begins, and the leader is seen when it is done
            let s = state(&b).0;
            (s.count, s.leader_hidden) == (0, 0)
        }),
        "{:?}",
        state(&b)
    );
    let s = state(&b).0;
    assert_eq!((s.leader_hidden, s.ends), (0, 1), "{s:?}");
    assert!([2, 3].contains(&s.ended), "a battle, or the control lost to it: {s:?}");
    b.stop();
}
