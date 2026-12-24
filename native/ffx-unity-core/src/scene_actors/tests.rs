// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane mp-scene-actors): lending, posing and giving back, over a small field in memory that the game's own
// character step (`Ch_CalcMain`, ffx-rust's port) runs on; then through the hooks of a bare executor.

use std::collections::HashMap;

use ffx_bridge::Mem;
use ffx_chara::layout as l;

use super::*;
use crate::map_jump::{BATTLE, BATTLE_PENDING, CURRENT_MAP, JUMP_REQUEST, MOVIE_PLAYING, TITLE_MAP};

const PAGE: u32 = 0x1000;
// past a bare executor's heap
const ARRAY: u32 = 0x4000_0000;
const SEQ: u32 = 0x4010_0000;
const WORKER: u32 = 0x4020_0000;
const CTRL_WORK_0: u32 = 0x0132_5ba0;
const PLAYER: u32 = 0x0130_0788;
const CHR_COUNT: u32 = 0x023c_44e0;
const CHR_ARRAY: u32 = 0x023c_44e4;
const SEQUENCE_HEAD: u32 = 0x0130_11d8;

const SET_SEQUENCE: u32 = 0x0083_7ac0;
const RESET_MOTION: u32 = 0x0082_b080;
const MOVE_MOTION: u32 = 0x0083_5bb0;
const NO_MOTION: u32 = 0x0083_7540;
const PUSH_APART: u32 = 0x0083_d3b0;
const ID_CHR_MOVE: u32 = 0x0083_e5f0;

const SLOTS: u32 = 60;
const NPC: u32 = 2;
const KEY: u32 = 0x2017;
const OTHER: u32 = 3;
const HELD_WEAPON: u32 = 4;
const EMPTY: u32 = 5;
/// The motions the room has for [`KEY`]: standing, and a wave.
const STAND: u32 = KEY << 16 | 0x1000;
const WAVE: u32 = KEY << 16 | 0x1001;
const RUN: u32 = KEY << 16 | 0x1002;

const fn chr(slot: u32) -> u32 {
    ARRAY + slot * l::SIZE
}

/// The game's memory by pages: what no page holds reads as unmapped to FFXU and as 0 to the game's code.
#[derive(Clone, Default)]
struct World {
    pages: HashMap<u32, Vec<u8>>,
    calls: Vec<(u32, Vec<u32>)>,
}

impl Mem for World {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) {
        for (a, o) in (addr..).zip(out) {
            *o = self.pages.get(&(a / PAGE)).map_or(0, |p| p[(a % PAGE) as usize]);
        }
    }
    fn write_bytes(&mut self, addr: u32, data: &[u8]) {
        for (a, b) in (addr..).zip(data) {
            self.pages.entry(a / PAGE).or_insert_with(|| vec![0; PAGE as usize])[(a % PAGE) as usize] = *b;
        }
    }
    fn image_base(&self) -> u32 {
        ffx_bridge::IMAGE_BASE
    }
}

impl Source for World {
    fn read(&self, addr: u32, out: &mut [u8]) -> bool {
        let last = addr.wrapping_add(u32::try_from(out.len()).unwrap().saturating_sub(1));
        if !self.pages.contains_key(&(addr / PAGE)) || !self.pages.contains_key(&(last / PAGE)) {
            return false;
        }
        self.read_bytes(addr, out);
        true
    }
}

impl Host for World {
    fn call(&mut self, addr: u32, args: &[u32]) -> u32 {
        self.calls.push((addr, args.to_vec()));
        match addr {
            SET_SEQUENCE => ffx_chara::motion::bridge::ch_set_sequence(self, args[0], args[1]),
            RESET_MOTION => {
                ffx_chara::chr::bridge::ch_reset_motion(self, args[0]);
                0
            }
            NO_MOTION => {
                ffx_chara::motion::bridge::ch_motion_set_null(self, args[0]);
                0
            }
            MOVE_MOTION => {
                ffx_chara::motion::bridge::ch_move_motion(self, args[0], &mut |w, f, a| w.call(f, a), &mut |_, _, _| 0.0);
                0
            }
            PUSH_APART => {
                ffx_sg::state::bridge::chr_move_push_apart(self, &mut |_, _, _| 1000.0);
                0
            }
            // a character on the ground takes its step (the walls are not here)
            ID_CHR_MOVE => {
                for (step, pos) in [(0x4c, l::POS), (0x54, l::POS + 8)] {
                    let v = self.f(args[0] + step) + self.f(args[0] + pos);
                    self.write(args[0] + pos, v);
                }
                0
            }
            _ => 0,
        }
    }
}

impl World {
    fn new() -> Self {
        let mut w = Self::default();
        for at in [CURRENT_MAP, BATTLE, JUMP_REQUEST, MOVIE_PLAYING, CTRL_WORK_0, PLAYER, CHR_COUNT, SEQUENCE_HEAD] {
            w.write(at, 0u32);
        }
        w.write(CURRENT_MAP, 53u32);
        w.write(CTRL_WORK_0, 3u8);
        w.write(CHR_ARRAY, ARRAY);
        w.write(CHR_COUNT, SLOTS);
        for slot in 0..SLOTS {
            w.write_bytes(chr(slot), &[0; l::SIZE as usize]);
        }
        w.person(0, 1, [0.0, 0.0, 0.0]);
        w.write(PLAYER, chr(0));
        w.person(NPC, KEY, [10.0, -1.0, 20.0]);
        w.person(OTHER, 0x2018, [50.0, 0.0, 50.0]);
        w.person(HELD_WEAPON, 0x4001, [0.0; 3]);
        w.write(chr(HELD_WEAPON) + l::BIND_PARENT, chr(0));
        // the sequences of the character KEY: one entry, two motions
        w.write(SEQUENCE_HEAD, SEQ);
        w.write(SEQ, [SEQ + 0x100, KEY, 0, 0, 0x55]);
        w.write(SEQ + 0x108, 3u16);
        w.write(SEQ + 0x10c, SEQ + 0x200);
        w.write(SEQ + 0x200, [0x1000u32, 0, 0, SEQ + 0x300]);
        w.write(SEQ + 0x210, [0x1001u32, 0, 0, SEQ + 0x310]);
        w.write(SEQ + 0x220, [0x1002u32, 0, 0, SEQ + 0x320]);
        w.write(chr(NPC) + l::MOTION_ID, STAND);
        w.write(chr(NPC) + l::MOVES, [STAND, WAVE, RUN]);
        // the worker that runs the NPC's script
        w.write(WORKER + 0xaa, 1u8);
        w.write(WORKER + 0x9c, chr(NPC));
        w
    }

    fn person(&mut self, slot: u32, key: u32, pos: [f32; 3]) {
        let c = chr(slot);
        self.write(c + l::ID, u16::try_from(key).unwrap());
        self.write(c + l::ACTIVE, 1u8);
        self.write(c + l::POS, pos);
        self.write(c + l::POS_NEXT, pos);
        self.write(c + l::ROT, 0.5f32);
        self.write(c + l::DIR, 0.5f32);
        self.write(c + l::CHG_RUN, 18.0f32);
        self.write(c + l::JIMEN, 1000.0f32);
        self.write(c + l::MOTION_LOOP, 0xffffu16);
    }

    fn f(&self, at: u32) -> f32 {
        Mem::read(self, at)
    }
    fn u(&self, at: u32) -> u32 {
        Mem::read(self, at)
    }
    fn b(&self, at: u32) -> u8 {
        Mem::read(self, at)
    }
    fn pos(&self, slot: u32) -> [f32; 3] {
        Mem::read(self, chr(slot) + l::POS)
    }
    fn hidden(&self, slot: u32) -> bool {
        self.b(chr(slot) + l::HIDE) & l::HIDE_EVENT != 0
    }
    fn record(&self, slot: u32) -> Vec<u8> {
        let mut b = vec![0; l::SIZE as usize];
        self.read_bytes(chr(slot), &mut b);
        // what every placing leaves behind, the game's own included: "placed", "look the ground up again", "redraw"
        for (at, n) in [(l::PNUM, 2), (l::DIRTY, 4), (l::FLAGS + 3, 1), (0x504, 4), (0x4c, 12), (0x878, 4)] {
            b[at as usize..(at + n) as usize].fill(0);
        }
        b
    }
    /// The game's own step of every character.
    fn calc(&mut self) {
        ffx_chara::handle::bridge::ch_calc_main(
            self,
            1.0 / 30.0,
            &mut |w, f, args| w.call(f, args),
            &mut |_, f, a| if f == ffx_chara::parts::bridge::CI_COS { a[0].cos() as f32 } else { a[0].sin() as f32 },
        );
    }
    fn played(&self) -> Vec<u32> {
        self.calls.iter().filter(|c| c.0 == SET_SEQUENCE).map(|c| c.1[1]).collect()
    }
}

/// One world tick: what the hook on `Ch_CalcMain` does.
fn tick(d: &Desk, w: &mut World, now: Instant) {
    d.before(w, now);
    w.calc();
    d.after(w);
}

fn pose(slot: u32, at: [f32; 3]) -> Pose {
    Pose { slot, x: at[0], y: at[1], z: at[2], yaw: 1.25, ..Pose::default() }
}

fn lent(w: &mut World, now: Instant) -> Desk {
    let d = Desk::new();
    d.borrow(w, NPC, KEY, now).unwrap();
    tick(&d, w, now);
    d
}

fn rows(d: &Desk) -> Vec<Row> {
    let mut rows = [Row::default(); MAX_LENT];
    let n = d.status(&mut rows).count as usize;
    rows[..n].to_vec()
}

fn why<T: std::fmt::Debug>(r: Result<T, String>) -> String {
    r.expect_err("refused")
}

#[test]
fn only_the_character_that_was_meant_is_lent() {
    let (mut w, now, d) = (World::new(), Instant::now(), Desk::new());
    assert!(why(d.borrow(&w, 128, KEY, now)).contains("0 to 127"));
    assert!(why(d.borrow(&w, SLOTS, KEY, now)).contains("nobody"), "past the table");
    assert!(why(d.borrow(&w, EMPTY, KEY, now)).contains("nobody"));
    assert!(why(d.borrow(&w, OTHER, KEY, now)).contains("another character"), "the wrong model");
    assert!(why(d.borrow(&w, 0, 1, now)).contains("player's own"));
    assert!(why(d.borrow(&w, HELD_WEAPON, 0x4001, now)).contains("only"), "a weapon");
    w.write(chr(OTHER) + l::BIND_PARENT, chr(NPC));
    assert!(why(d.borrow(&w, OTHER, 0x2018, now)).contains("carried"));
    w.write(chr(OTHER) + l::BIND_PARENT, 0u32);
    w.write(chr(OTHER) + l::FLAGS, 0x40u32);
    assert!(why(d.borrow(&w, OTHER, 0x2018, now)).contains("animates"));
    assert_eq!((d.active(), rows(&d).len()), (false, 0), "a refusal lends nothing");

    d.borrow(&w, NPC, KEY, now).unwrap();
    assert!(d.active());
    assert_eq!(rows(&d), [Row { slot: NPC, key: KEY, flags: 0 }], "asked for");
    assert!(why(d.borrow(&w, NPC, KEY, now)).contains("already"));
    tick(&d, &mut w, now);
    assert_eq!(rows(&d), [Row { slot: NPC, key: KEY, flags: ROW_HELD }]);
}

#[test]
fn nothing_is_lent_outside_a_free_field() {
    let now = Instant::now();
    let cases: [(&str, fn(&mut World)); 9] = [
        ("battle", |w| w.write(BATTLE, 1u8)),
        ("battle", |w| w.write(BATTLE_PENDING, 2u8)),
        ("changing", |w| w.write(JUMP_REQUEST, 1u32)),
        ("no field", |w| w.write(CURRENT_MAP, TITLE_MAP)),
        ("no field", |w| w.write(CURRENT_MAP, 0u32)),
        ("no field", |w| w.write(CHR_ARRAY, 0u32)),
        ("scene", |w| w.write(MOVIE_PLAYING, 1u32)),
        ("scene", |w| w.write(CTRL_WORK_0, 1u8)),
        ("scene", |w| w.write(PLAYER, 0u32)),
    ];
    for (i, (says, change)) in cases.into_iter().enumerate() {
        let (mut w, d) = (World::new(), Desk::new());
        change(&mut w);
        let said = why(d.borrow(&w, NPC, KEY, now));
        assert!(said.contains(says), "case {i}: {said}");
        let said = why(d.hide_leader(&w, true, now));
        assert!(said.contains(says), "case {i}, the leader: {said}");
        assert!(!d.active(), "case {i}");
    }
    let d = Desk::new();
    assert!(why(d.borrow(&World::default(), NPC, KEY, now)).contains("no field"), "no game's memory");
}

#[test]
fn forty_eight_at_once() {
    let (mut w, now, d) = (World::new(), Instant::now(), Desk::new());
    for slot in 6..SLOTS {
        w.person(slot, 0x2100 + slot, [0.0; 3]);
    }
    for slot in 6..6 + 48 {
        d.borrow(&w, slot, 0x2100 + slot, now).unwrap();
    }
    assert!(why(d.borrow(&w, NPC, KEY, now)).contains("48"));
    d.release(6, now).unwrap();
    d.borrow(&w, NPC, KEY, now).unwrap();
}

#[test]
fn a_pose_is_checked_whole_before_any_of_it_counts() {
    let (mut w, now) = (World::new(), Instant::now());
    let d = lent(&mut w, now);
    let good = pose(NPC, [1.0, 2.0, 3.0]);
    let bad = [
        Pose { x: f32::NAN, ..good },
        Pose { y: f32::INFINITY, ..good },
        Pose { z: f32::NEG_INFINITY, ..good },
        Pose { x: 100_001.0, ..good },
        Pose { z: -100_001.0, ..good },
        Pose { yaw: f32::NAN, ..good },
        Pose { yaw: 12.6, ..good },
        Pose { yaw: -12.6, ..good },
        Pose { flags: 1 << 9, ..good },
        Pose { flags: POSE_HIDE | POSE_SHOW, ..good },
        Pose { flags: POSE_FRAME, frame: -1, ..good },
        Pose { flags: POSE_CLIP, clip_start: 0x200, clip_end: 0x100, ..good },
        Pose { flags: POSE_CLIP, clip_start: -1, clip_end: 0x100, ..good },
        Pose { flags: POSE_LOOPS, loops: -1, ..good },
        Pose { flags: POSE_LOOPS, loops: 0x8000, ..good },
        Pose { flags: POSE_GAIT, gait: f32::NAN, ..good },
        Pose { flags: POSE_GAIT, gait: -1.0, ..good },
        Pose { flags: POSE_GAIT, gait: 200.5, ..good },
    ];
    for p in bad {
        why(d.pose(&p, now));
    }
    assert!(why(d.pose(&pose(OTHER, [0.0; 3]), now)).contains("not borrowed"));
    assert!(why(d.pose(&pose(4000, [0.0; 3]), now)).contains("0 to 127"));
    tick(&d, &mut w, now);
    assert_eq!(w.pos(NPC), [10.0, -1.0, 20.0], "none of them reached the game");
    assert_eq!(w.pos(OTHER), [50.0, 0.0, 50.0]);
    for yaw in [12.566, -12.566] {
        d.pose(&Pose { x: 1e5, z: -1e5, yaw, ..good }, now).unwrap();
    }
}

#[test]
fn a_lent_character_is_where_the_pose_says_and_the_script_cannot_move_it() {
    let (mut w, now) = (World::new(), Instant::now());
    let c = chr(NPC);
    w.write(c + l::SP, 37.7f32); // its script had it running, on the ground, and others bump into it
    w.write(c + l::GRAV_MODE, 1i8);
    w.write(c + l::MOTION_TYPE, 2u8);
    let walks = {
        let mut free = w.clone();
        free.calc();
        free.pos(NPC)
    };
    assert_ne!(walks, w.pos(NPC), "left alone it walks");

    let d = lent(&mut w, now);
    assert_eq!(w.pos(NPC), [10.0, -1.0, 20.0], "lent, not posed yet: it stands");
    assert!(d.holds_worker(&w, WORKER), "its worker's step waits");
    w.write(WORKER + 0x9c, chr(OTHER));
    assert!(!d.holds_worker(&w, WORKER), "nobody else's");
    w.write(WORKER + 0x9c, c);
    w.write(WORKER + 0xaa, 4u8);
    assert!(!d.holds_worker(&w, WORKER), "not bound to a character");

    d.pose(&pose(NPC, [-30.0, 5.5, 70.0]), now).unwrap();
    for _ in 0..3 {
        tick(&d, &mut w, now);
        assert_eq!(w.pos(NPC), [-30.0, 5.5, 70.0]);
        assert_eq!((w.f(c + l::ROT), w.f(c + l::DIR)), (1.25, 1.25));
    }
    assert_eq!(rows(&d)[0].flags, ROW_HELD | ROW_POSED);
    // what the character's step needed changed is the script's own again between the steps
    assert_eq!(w.f(c + l::SP), 37.7);
    assert_eq!((w.b(c + l::GRAV_MODE), w.b(c + l::MOTION_TYPE)), (1, 2));
    assert_eq!(w.u(c + l::FLAGS) & (l::F_MAP_ID | l::F_NO_BODY_HIT), 0);
    assert_eq!(w.pos(OTHER), [50.0, 0.0, 50.0], "nobody else moved");
}

#[test]
fn a_released_character_is_the_games_again_to_the_byte() {
    let (mut w, now) = (World::new(), Instant::now());
    w.write(chr(NPC) + l::SP, 12.0f32);
    let before = w.record(NPC);
    let d = lent(&mut w, now);
    d.pose(&Pose { flags: POSE_HIDE, ..pose(NPC, [99.0, 1.0, 99.0]) }, now).unwrap();
    tick(&d, &mut w, now);
    assert!(w.hidden(NPC));
    assert_ne!(w.record(NPC), before);
    d.release(NPC, now).unwrap();
    assert!(why(d.pose(&pose(NPC, [0.0; 3]), now)).contains("not borrowed"), "at once, for who asks");
    d.boundary(&mut w, now);
    assert_eq!(w.record(NPC), before);
    assert!(!d.holds_worker(&w, WORKER));
    assert!(!d.active(), "and the hooks are idle again");
    assert!(why(d.release(NPC, now)).contains("not borrowed"));

    // all at once, and again right after
    for slot in [NPC, OTHER] {
        d.borrow(&w, slot, u32::from(Mem::read::<u16>(&w, chr(slot))), now).unwrap();
        d.pose(&pose(slot, [1.0; 3]), now).unwrap();
    }
    tick(&d, &mut w, now);
    d.release_all(false, now);
    d.borrow(&w, NPC, KEY, now).unwrap();
    w.calls.clear();
    d.before(&mut w, now);
    d.after(&mut w);
    assert_eq!(w.pos(OTHER), [50.0, 0.0, 50.0]);
    assert_eq!(w.pos(NPC), [10.0, -1.0, 20.0], "a new loan starts from the character's own place");
}

#[test]
fn what_the_script_did_meanwhile_is_what_it_gets_back() {
    let (mut w, now) = (World::new(), Instant::now());
    let d = lent(&mut w, now);
    d.pose(&Pose { flags: POSE_SHOW, ..pose(NPC, [99.0, 1.0, 99.0]) }, now).unwrap();
    tick(&d, &mut w, now);
    // it put the person by the door, turned it and hid it
    w.write(chr(NPC) + l::POS, [5.0f32, 6.0, 7.0]);
    w.write(chr(NPC) + l::ROT, -2.0f32);
    w.write(chr(NPC) + l::HIDE, l::HIDE_EVENT);
    d.game_hides(chr(NPC), true);
    tick(&d, &mut w, now);
    assert_eq!(w.pos(NPC), [99.0, 1.0, 99.0], "still posed");
    assert!(!w.hidden(NPC), "and shown, as the pose says");
    d.release(NPC, now).unwrap();
    d.boundary(&mut w, now);
    assert_eq!(w.pos(NPC), [5.0, 6.0, 7.0]);
    assert_eq!(w.f(chr(NPC) + l::ROT), -2.0);
    assert!(w.hidden(NPC));
}

#[test]
fn a_motion_plays_only_when_the_room_has_it() {
    let (mut w, now) = (World::new(), Instant::now());
    let c = chr(NPC);
    w.write(c + l::MOTION_SCRIPTED, 1u8);
    w.write(c + l::MOTION_LOOPS_LEFT, 3u16);
    w.write(c + 0x754, 0x100u16);
    let d = lent(&mut w, now);
    let p = pose(NPC, [1.0; 3]);
    d.pose(&Pose { motion: KEY << 16 | 0x1007, ..p }, now).unwrap();
    tick(&d, &mut w, now);
    assert_eq!((w.u(c + l::MOTION_ID), w.played().len()), (STAND, 0), "not asked of the game at all");
    assert_eq!(rows(&d)[0].flags, ROW_HELD | ROW_POSED | ROW_NO_MOTION);
    d.pose(&Pose { motion: 0x2018_1000, ..p }, now).unwrap();
    tick(&d, &mut w, now);
    assert!(w.played().is_empty(), "another character's motion that this one has no list for");

    d.pose(&Pose { motion: WAVE, ..p }, now).unwrap();
    tick(&d, &mut w, now);
    tick(&d, &mut w, now);
    d.pose(&Pose { motion: WAVE, ..p }, now).unwrap();
    tick(&d, &mut w, now);
    assert_eq!((w.u(c + l::MOTION_ID), w.played()), (WAVE, vec![WAVE]), "started once");
    assert_eq!(rows(&d)[0].flags, ROW_HELD | ROW_POSED);

    d.release_all(false, now);
    d.boundary(&mut w, now);
    assert_eq!(w.u(c + l::MOTION_ID), STAND);
    assert_eq!(Mem::read::<u16>(&w, c + l::MOTION_LOOP), 3, "with the rounds it had left");
}

#[test]
fn a_gait_plays_the_characters_own_stand_walk_and_run_on_the_spot() {
    let (mut w, now) = (World::new(), Instant::now());
    let c = chr(NPC);
    w.write(c + l::MOTION_SCRIPTED, 1u8); // its script plays it something
    let d = lent(&mut w, now);
    for (gait, motion) in [(12.0, WAVE), (37.7, RUN), (0.0, STAND)] {
        let p = Pose { gait, flags: POSE_GAIT, ..pose(NPC, [gait, 1.0, 2.0]) };
        d.pose(&p, now).unwrap();
        for _ in 0..2 {
            tick(&d, &mut w, now);
            assert_eq!((w.u(c + l::MOTION_ID), w.pos(NPC)), (motion, [gait, 1.0, 2.0]), "gait {gait}");
        }
    }
    assert_eq!(w.f(c + l::SP), 0.0);
    // where the motion asked for is not loaded, too
    d.pose(&Pose { gait: 12.0, motion: KEY << 16 | 0x1007, flags: POSE_GAIT, ..pose(NPC, [0.0; 3]) }, now).unwrap();
    tick(&d, &mut w, now);
    assert_eq!((w.u(c + l::MOTION_ID), rows(&d)[0].flags & ROW_NO_MOTION), (WAVE, ROW_NO_MOTION));
    d.release(NPC, now).unwrap();
    d.boundary(&mut w, now);
    assert_eq!((w.u(c + l::MOTION_ID), w.b(c + l::MOTION_SCRIPTED)), (STAND, 1), "its script's again");
}

#[test]
fn who_had_no_motion_has_none_again() {
    // Besaid's beach, slot 1: a party member who waits at the origin and never played anything (the live test found it)
    let (mut w, now) = (World::new(), Instant::now());
    let c = chr(NPC);
    w.write(c + l::MOTION_ID, 0u32);
    w.write(c + l::MOTION_SCRIPTED, 1u8);
    w.write(c + 0x714, 0u32);
    let d = lent(&mut w, now);
    d.pose(&Pose { gait: 12.0, flags: POSE_GAIT, ..pose(NPC, [1.0; 3]) }, now).unwrap();
    tick(&d, &mut w, now);
    assert_eq!(w.u(c + l::MOTION_ID), WAVE);
    d.release(NPC, now).unwrap();
    d.boundary(&mut w, now);
    assert_eq!((w.u(c + l::MOTION_ID), w.u(c + 0x714), w.b(c + l::MOTION_SCRIPTED)), (0, 0, 1));
}

#[test]
fn a_frame_is_taken_only_inside_the_same_clip() {
    let (mut w, now) = (World::new(), Instant::now());
    let c = chr(NPC);
    let clip = |w: &mut World| {
        w.write(c + 0x718, 0x100u32); // from frame 1
        w.write(c + 0x71c, 0x1fffu32); // to before frame 32
        w.write(c + l::MOTION_FRAME, 0x400u32);
        w.write(c + 0x73e, 0u8);
    };
    clip(&mut w);
    let d = lent(&mut w, now);
    let p = Pose { flags: POSE_FRAME | POSE_CLIP | POSE_LOOPS, clip_start: 0x100, clip_end: 0x2000, ..pose(NPC, [1.0; 3]) };
    let frame = |w: &World| w.u(c + l::MOTION_FRAME);

    d.pose(&Pose { frame: 0x980, loops: 7, ..p }, now).unwrap();
    tick(&d, &mut w, now);
    assert_eq!((frame(&w), Mem::read::<u16>(&w, c + l::MOTION_LOOPS_LEFT)), (0x980, 7));
    w.write(c + l::MOTION_FRAME, 0xa80u32);
    tick(&d, &mut w, now);
    assert_eq!(frame(&w), 0xa80, "once a pose: between poses it plays on by itself");
    for wrong in [
        Pose { frame: 0x2000, ..p },
        Pose { frame: 0x80, ..p },
        Pose { frame: 0x500, clip_end: 0x3000, loops: 9, ..p },
    ] {
        d.pose(&wrong, now).unwrap();
        tick(&d, &mut w, now);
        assert_eq!(frame(&w), 0xa80, "{wrong:?}");
    }
    assert_eq!(Mem::read::<u16>(&w, c + l::MOTION_LOOPS_LEFT), 0, "the last good one's");

    // one whose rounds are over plays again when it is told its rounds
    w.write(c + 0x754, 0u16);
    d.pose(&Pose { flags: POSE_FRAME, frame: 0x200, ..p }, now).unwrap();
    tick(&d, &mut w, now);
    assert_eq!((frame(&w), Mem::read::<u16>(&w, c + 0x754)), (0x200, 0));
    d.pose(&Pose { frame: 0x100, loops: 1, ..p }, now).unwrap();
    tick(&d, &mut w, now);
    assert_eq!((frame(&w), Mem::read::<u16>(&w, c + 0x754)), (0x100, 0x100));

    // a motion that starts now has no clip before the game's next step: the frame waits for it
    d.pose(&Pose { motion: WAVE, frame: 0x700, ..p }, now).unwrap();
    tick(&d, &mut w, now);
    assert_ne!(frame(&w), 0x700);
    clip(&mut w);
    tick(&d, &mut w, now);
    assert_eq!(frame(&w), 0x700);
}

#[test]
fn everything_goes_back_by_itself_when_the_field_is_no_longer_the_players() {
    let now = Instant::now();
    let cases: [(End, fn(&mut World)); 8] = [
        (End::RoomChange, |w| w.write(JUMP_REQUEST, 1u32)),
        (End::RoomChange, |w| w.write(CURRENT_MAP, 54u32)),
        (End::Battle, |w| w.write(BATTLE, 1u8)),
        (End::Battle, |w| w.write(BATTLE_PENDING, 2u8)),
        (End::Control, |w| w.write(CTRL_WORK_0, 1u8)),
        (End::Control, |w| w.write(MOVIE_PLAYING, 1u32)),
        (End::Control, |w| w.write(PLAYER, 0u32)),
        (End::NoField, |w| w.write(CURRENT_MAP, TITLE_MAP)),
    ];
    for (i, (reason, change)) in cases.into_iter().enumerate() {
        for at_boundary in [false, true] {
            let mut w = World::new();
            let (npc, leader) = (w.record(NPC), w.record(0));
            let d = lent(&mut w, now);
            d.pose(&Pose { motion: WAVE, flags: POSE_HIDE, ..pose(NPC, [99.0; 3]) }, now).unwrap();
            d.hide_leader(&w, true, now).unwrap();
            tick(&d, &mut w, now);
            assert!(w.hidden(0) && w.hidden(NPC), "case {i}");
            change(&mut w);
            if at_boundary { d.boundary(&mut w, now) } else { d.before(&mut w, now) }
            assert_eq!(w.record(0), leader, "case {i}: the leader is seen again");
            assert_eq!((w.pos(NPC), w.hidden(NPC)), ([10.0, -1.0, 20.0], false), "case {i}");
            assert_eq!(w.u(chr(NPC) + l::MOTION_ID), STAND, "case {i}");
            assert_eq!(npc.len(), w.record(NPC).len());
            let s = d.status(&mut []);
            assert_eq!((s.count, s.leader_hidden, s.ended, s.ends), (0, 0, reason as u32, 1), "case {i}");
            assert!(!d.active(), "case {i}");
            assert!(why(d.pose(&pose(NPC, [0.0; 3]), now)).contains("not borrowed"));
        }
    }
}

#[test]
fn a_slot_that_was_freed_or_given_to_someone_else_is_left_alone() {
    let now = Instant::now();
    for reused in [false, true] {
        let mut w = World::new();
        let d = lent(&mut w, now);
        d.pose(&Pose { flags: POSE_HIDE, ..pose(NPC, [99.0; 3]) }, now).unwrap();
        tick(&d, &mut w, now);
        if reused {
            w.person(NPC, 0x2044, [7.0, 7.0, 7.0]);
            w.write(chr(NPC) + l::HIDE, 0u8);
        } else {
            w.write(chr(NPC) + l::ACTIVE, 0u8);
        }
        let mut left_alone = w.clone();
        left_alone.calc();
        tick(&d, &mut w, now);
        assert_eq!(w.record(NPC), left_alone.record(NPC), "reused {reused}: whoever is there now is not touched");
        assert_eq!((rows(&d).len(), d.active()), (0, false));
    }
    // told so by the game, before it frees it
    let mut w = World::new();
    let d = lent(&mut w, now);
    d.pose(&pose(NPC, [99.0; 3]), now).unwrap();
    tick(&d, &mut w, now);
    d.disposed(chr(NPC));
    assert!(!d.holds_worker(&w, WORKER));
    assert!(why(d.pose(&pose(NPC, [0.0; 3]), now)).contains("not borrowed"));
    // who became the player's own character is given back
    let mut w = World::new();
    let d = lent(&mut w, now);
    d.pose(&pose(NPC, [99.0; 3]), now).unwrap();
    tick(&d, &mut w, now);
    w.write(PLAYER, chr(NPC));
    tick(&d, &mut w, now);
    assert_eq!((w.pos(NPC), rows(&d).len()), ([10.0, -1.0, 20.0], 0));
}

#[test]
fn a_hidden_leader_still_walks() {
    let (mut w, now, d) = (World::new(), Instant::now(), Desk::new());
    let leader = w.record(0);
    d.hide_leader(&w, true, now).unwrap();
    assert_eq!(d.status(&mut []).leader_hidden, 1);
    tick(&d, &mut w, now);
    assert!(w.hidden(0) && w.hidden(HELD_WEAPON), "and what is in the hands with it");
    assert!(!w.hidden(NPC));
    let from = w.pos(0);
    let mut seen = w.clone();
    let shown = Desk::new();
    seen.write(chr(0) + l::HIDE, 0u8);
    for w in [&mut w, &mut seen] {
        w.write(chr(0) + l::SP, 37.7f32); // the stick
    }
    tick(&d, &mut w, now);
    tick(&shown, &mut seen, now);
    assert_ne!(w.pos(0), from);
    assert_eq!(w.pos(0), seen.pos(0), "as far as one who is seen");

    w.write(chr(0) + l::SP, 0f32);
    w.write(chr(0) + l::POS, from);
    d.hide_leader(&w, false, now).unwrap();
    d.boundary(&mut w, now);
    assert_eq!(w.record(0)[l::HIDE as usize..][..2], leader[l::HIDE as usize..][..2]);
    assert!(!w.hidden(HELD_WEAPON));
    assert!(!d.active());
    d.hide_leader(&World::default(), false, now).unwrap(); // showing is never refused
}

#[test]
fn the_leader_is_shown_only_when_the_game_does_too() {
    let (mut w, now, d) = (World::new(), Instant::now(), Desk::new());
    d.hide_leader(&w, true, now).unwrap();
    tick(&d, &mut w, now);
    // the game shows and hides him itself meanwhile
    w.write(chr(0) + l::HIDE, 0u8);
    d.game_hides(chr(0), false);
    tick(&d, &mut w, now);
    assert!(w.hidden(0), "still ours to hide");
    d.game_hides(chr(0), true);
    d.game_hides_calc(chr(0), 1);
    d.hide_leader(&w, false, now).unwrap();
    d.boundary(&mut w, now);
    assert!(w.hidden(0), "the game hid him: he stays hidden");
    assert_eq!(w.b(chr(0) + l::HIDE_CALC), 1);

    // another character becomes the leader: he is the hidden one now
    let mut w = World::new();
    d.hide_leader(&w, true, now).unwrap();
    tick(&d, &mut w, now);
    w.write(PLAYER, chr(OTHER));
    tick(&d, &mut w, now);
    assert_eq!((w.hidden(0), w.hidden(OTHER)), (false, true));
    d.release_all(true, now);
    d.boundary(&mut w, now);
    assert_eq!((w.hidden(0), w.hidden(OTHER), d.active()), (false, false, false));
}

#[test]
fn ten_silent_seconds_give_everything_back() {
    let (mut w, start) = (World::new(), Instant::now());
    let at = |s: f64| start + Duration::from_secs_f64(s);
    let d = lent(&mut w, start);
    d.pose(&pose(NPC, [99.0; 3]), start).unwrap();
    d.hide_leader(&w, true, start).unwrap();
    tick(&d, &mut w, at(9.9));
    assert_eq!((w.pos(NPC), w.hidden(0)), ([99.0; 3], true));
    d.beat(at(9.9));
    tick(&d, &mut w, at(19.8));
    assert_eq!((w.pos(NPC), w.hidden(0)), ([99.0; 3], true), "a beat is enough");
    d.boundary(&mut w, at(20.0));
    assert_eq!((w.pos(NPC), w.hidden(0)), ([10.0, -1.0, 20.0], false));
    let s = d.status(&mut []);
    assert_eq!((s.ended, s.leader_hidden, d.active()), (End::Silence as u32, 0, false));
    // the frontend back after a stall may ask again
    d.borrow(&w, NPC, KEY, at(21.0)).unwrap();
    tick(&d, &mut w, at(21.0));
    assert_eq!(rows(&d)[0].flags, ROW_HELD);
}

#[test]
fn a_game_that_stopped_leaves_nothing_behind() {
    let (mut w, now) = (World::new(), Instant::now());
    let d = lent(&mut w, now);
    d.hide_leader(&w, true, now).unwrap();
    d.reset();
    assert_eq!((d.status(&mut []), d.active()), (Status::default(), false));
    let same = w.record(0);
    tick(&d, &mut w, now);
    assert_eq!(w.record(0), same);
}

#[test]
fn a_motion_that_was_its_own_all_along_gets_its_rounds_back() {
    let (mut w, now) = (World::new(), Instant::now());
    let c = chr(NPC);
    w.write(c + 0x71c, 0x1fffu32);
    w.write(c + 0x754, 0x100u16); // endless
    let d = lent(&mut w, now);
    d.pose(&Pose { motion: STAND, flags: POSE_LOOPS, loops: 1, ..pose(NPC, [1.0; 3]) }, now).unwrap();
    tick(&d, &mut w, now);
    tick(&d, &mut w, now);
    assert_eq!(Mem::read::<u16>(&w, c + l::MOTION_LOOPS_LEFT), 1);
    w.write(c + 0x754, 0u16); // it ended
    d.release(NPC, now).unwrap();
    d.boundary(&mut w, now);
    assert_eq!((w.u(c + l::MOTION_ID), w.played().len()), (STAND, 0), "not started again");
    assert_eq!(Mem::read::<[u16; 1]>(&w, c + l::MOTION_LOOPS_LEFT), [0]);
    assert_eq!(Mem::read::<u16>(&w, c + 0x754), 0x100, "and it goes on for ever, as before");
}

#[test]
fn the_steps_jobs_are_done_before_its_flags_are_touched() {
    // Ch_CalcMiddle_Batch writes a character's flags on another thread: a flag put back beside it could be lost
    const WAIT: u32 = 0x00a4_4b80;
    let (mut w, now) = (World::new(), Instant::now());
    let d = Desk::new();
    let mut idle = w.clone();
    tick(&d, &mut idle, now);
    let own = |w: &World| w.calls.iter().filter(|c| c.0 == WAIT).count();
    let by_the_game = own(&idle);
    d.borrow(&w, NPC, KEY, now).unwrap();
    tick(&d, &mut w, now);
    assert_eq!(own(&w), by_the_game + 2, "before the pose goes in and before the flags go back");
    assert_eq!((w.calls.first().unwrap().0, w.calls.last().unwrap().0), (WAIT, WAIT));
}

#[test]
fn who_is_picked_up_by_another_is_let_go() {
    let (mut w, now) = (World::new(), Instant::now());
    let d = lent(&mut w, now);
    d.pose(&pose(NPC, [99.0; 3]), now).unwrap();
    tick(&d, &mut w, now);
    w.write(chr(NPC) + l::BIND_PARENT, chr(OTHER));
    d.boundary(&mut w, now);
    assert_eq!((w.pos(NPC), d.active()), ([10.0, -1.0, 20.0], false));
}

// ---- the hooks

const CALC_MAIN: u32 = 0x0083_2e10;
const WORKER_FRAME: u32 = 0x0086_66e0;
const SET_HIDE_EVENT: u32 = 0x0082_b2c0;
const UC_OFF: u32 = 0x0087_19e0;
const SET_UP_FOR_BATTLE: u32 = 0x0086_6240;
const REMOVE_FOR_BATTLE: u32 = 0x0086_5dc0;
const DISPOSE_ALL: u32 = 0x0082_68e0;
const DISPOSE: u32 = 0x0082_66f0;

thread_local! {
    /// The NPC's place when the game's own function got its turn.
    static FOUND: std::cell::RefCell<Vec<(u32, [f32; 3])>> = const { std::cell::RefCell::new(Vec::new()) };
}

/// Stands for the game's function: notes how it found the NPC.
fn found(e: &mut ffx_host::exec::Exec, _: &ffx_host::table::Args, next: ffx_host::exec::Next) -> ffx_host::table::Ret {
    let at = (next.addr(e), e.mem().read(chr(NPC) + l::POS));
    FOUND.with_borrow_mut(|f| f.push(at));
    ffx_host::table::Ret::eax(0)
}

fn exec(answered: &[u32]) -> ffx_host::exec::Exec {
    let mut table = ffx_host::ports::ported();
    for &addr in answered {
        assert!(table.chain(addr, ffx_host::table::Link::Rust(found)), "no port at {addr:#x}");
    }
    register(&mut table);
    let e = crate::test_support::test_exec(table);
    for (at, len) in [(ARRAY, 0x4_0000), (SEQ, 0x1000), (WORKER, 0x1000)] {
        e.arena().map(at, len, "scene_actors_test").unwrap();
    }
    for (page, bytes) in World::new().pages {
        e.mem().write_bytes(page * PAGE, &bytes);
    }
    for slot in 0..SLOTS {
        e.mem().write(chr(slot) + l::FLAGS, l::F_MAP_ID | l::F_NO_BODY_HIT); // no room to stand in here
    }
    e
}

fn run(e: &mut ffx_host::exec::Exec, addr: u32, words: &[u32]) -> u32 {
    let r = e.call_cdecl(addr, words);
    assert!(e.stopped().is_none(), "{addr:#x} stopped: {:?}", e.stopped());
    r.unwrap()
}

/// One process per scene: the hooks share the library's one [`DESK`].
#[test]
fn the_games_own_step_shows_the_pose_through_the_hooks() {
    if !crate::test_support::alone("scene_actors::tests::the_games_own_step_shows_the_pose_through_the_hooks") {
        return;
    }
    // the jobs that pose the bones have no workers here
    let mut e = exec(&[0x00a4_4b80, 0x00a4_4b90, WORKER_FRAME]);
    let step = [(1.0f32 / 30.0).to_bits()];
    let place = |e: &ffx_host::exec::Exec| -> [f32; 3] { e.mem().read(chr(NPC) + l::POS) };
    let worker_steps = |e: &mut ffx_host::exec::Exec| {
        FOUND.with_borrow_mut(Vec::clear);
        run(e, WORKER_FRAME, &[WORKER, 0]);
        FOUND.with_borrow(Vec::len)
    };
    run(&mut e, CALC_MAIN, &step);
    assert_eq!((place(&e), worker_steps(&mut e)), ([10.0, -1.0, 20.0], 1), "idle, the hooks only go on");

    let now = Instant::now();
    DESK.borrow(e.arena(), NPC, KEY, now).unwrap();
    DESK.pose(&pose(NPC, [30.0, 2.0, 40.0]), now).unwrap();
    DESK.hide_leader(e.arena(), true, now).unwrap();
    run(&mut e, CALC_MAIN, &step);
    assert_eq!((place(&e), worker_steps(&mut e)), ([30.0, 2.0, 40.0], 0));
    assert_eq!(e.mem().read::<[u8; 2]>(chr(0) + l::HIDE), [1, 1]);
    run(&mut e, SET_HIDE_EVENT, &[chr(NPC), 1]);
    DESK.pose(&Pose { flags: POSE_SHOW, ..pose(NPC, [30.0, 2.0, 40.0]) }, now).unwrap();
    run(&mut e, CALC_MAIN, &step);
    assert_eq!(e.mem().read::<u8>(chr(NPC) + l::HIDE), 0);

    DESK.release_all(true, now);
    observe(&mut e);
    assert_eq!((place(&e), worker_steps(&mut e)), ([10.0, -1.0, 20.0], 1));
    assert_eq!(e.mem().read::<u8>(chr(NPC) + l::HIDE), 1, "as its script left it");
    assert_eq!(e.mem().read::<[u8; 2]>(chr(0) + l::HIDE), [0, 0]);
    assert!(!DESK.active());
}

#[test]
fn a_scene_a_battle_and_a_room_change_find_everyone_in_place() {
    if !crate::test_support::alone("scene_actors::tests::a_scene_a_battle_and_a_room_change_find_everyone_in_place") {
        return;
    }
    let takers = [
        (UC_OFF, End::Control),
        (SET_UP_FOR_BATTLE, End::Battle),
        (REMOVE_FOR_BATTLE, End::Battle),
        (DISPOSE_ALL, End::RoomChange),
    ];
    let mut e = exec(&[UC_OFF, SET_UP_FOR_BATTLE, REMOVE_FOR_BATTLE, DISPOSE_ALL, DISPOSE, 0x00a4_4b80, 0x00a4_4b90]);
    let now = Instant::now();
    let lend = |e: &mut ffx_host::exec::Exec| {
        DESK.borrow(e.arena(), NPC, KEY, now).unwrap();
        DESK.pose(&pose(NPC, [30.0, 2.0, 40.0]), now).unwrap();
        DESK.hide_leader(e.arena(), true, now).unwrap();
        run(e, CALC_MAIN, &[(1.0f32 / 30.0).to_bits()]);
        assert_eq!(e.mem().read::<[f32; 3]>(chr(NPC) + l::POS), [30.0, 2.0, 40.0]);
        FOUND.with_borrow_mut(Vec::clear);
    };
    for (addr, reason) in takers {
        lend(&mut e);
        run(&mut e, addr, &[0]);
        let found = FOUND.with_borrow(|f| f.iter().filter(|f| f.0 == addr).copied().collect::<Vec<_>>());
        assert_eq!(found, [(addr, [10.0, -1.0, 20.0])], "given back before the game goes on");
        assert_eq!(e.mem().read::<u8>(chr(0) + l::HIDE), 0);
        assert_eq!((DESK.status(&mut []).ended, DESK.active()), (reason as u32, false), "{addr:#x}");
    }
    lend(&mut e);
    run(&mut e, DISPOSE, &[chr(NPC)]);
    assert_eq!(rows(&DESK).len(), 0, "one freed is one less");
    assert_eq!(DESK.status(&mut []).leader_hidden, 1, "and nothing else");
}
