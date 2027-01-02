// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane mp-duel-six-actor-spike).

//! The duel's rules, on the game's own functions over a bare image. The battle itself is played in
//! `tests/battle_sync_drive.rs` (`a_duel_...`).

use super::super::tests::fresh;
use super::*;
use ffx_battle::actor::ACTOR_SIZE;
use ffx_host::table::{Entry, Port};

/// Spare mapped memory of the test's image.
const ACTORS: u32 = 0x0220_0000;
const FILE: u32 = 0x0224_0000;
const TABLES: u32 = 0x0225_0000;
const COMMANDS: u32 = 0x0225_8000;
const VEC: u32 = 0x0226_0000;
/// `MsBtlGetPos(write, actor, group, kind, index, vec)`.
const BTL_GET_POS: u32 = 0x007a_bfe0;

/// Whether a duel's battle runs, for tests that need no more of one.
pub(in super::super) fn pretend(on: bool) {
    ON.store(on, Ordering::Release);
}

/// `a` and `b` fight a duel, already in their places.
pub(in super::super) fn fight(e: &mut Exec, a: &[u8], b: &[u8]) {
    begin(e, Run { loaded: true, ..Run::new(setup(a, b), &block([0, 1, 2], &[3])) }, 0);
}

pub(in super::super) fn setup(a: &[u8], b: &[u8]) -> Setup {
    let team = |of: &[u8]| std::array::from_fn(|k| of.get(k).copied().unwrap_or(NOBODY));
    Setup {
        team_a: team(a),
        team_b: team(b),
        given: 0,
        flags: 0,
        shared_b: [0xb0; SHARED_LEN],
        bag_b: [0; BAG],
        abilities: [[0; ABILITIES]; 7],
    }
}

/// A save block with these party lists.
pub(in super::super) fn block(front: [u8; 3], reserve: &[u8]) -> Vec<u8> {
    let mut b = vec![0; SAVE_BLOCK_LEN];
    b[IN_PARTY..][..3].copy_from_slice(&front);
    b[OUT_PARTY..][..17].fill(NOBODY);
    b[OUT_PARTY..][..reserve.len()].copy_from_slice(reserve);
    b
}

#[test]
fn only_teams_the_block_can_load_make_a_duel() {
    let good = block([0, 1, 2], &[3, 4, 5, 6]);
    assert!(setup(&[0, 1, 2], &[3, 4, 5]).fits(&good));
    assert!(setup(&[6], &[0, 5]).fits(&block([6, NOBODY, NOBODY], &[0, 5, 1])), "fewer than three");
    let bad = |a: &[u8], b: &[u8]| !setup(a, b).fits(&good);
    assert!(bad(&[0, 2, 1], &[3, 4, 5]), "another order in front");
    assert!(bad(&[0, 1, 2], &[4, 3, 5]) && bad(&[0, 1, 2], &[3, 4, 6]), "other reserves");
    assert!(bad(&[0, 1, 2], &[]) && bad(&[], &[3]), "an empty team");
    assert!(!setup(&[0, 1, 2], &[2, 4]).fits(&block([0, 1, 2], &[2, 4])), "on both sides");
    assert!(!setup(&[0, 1, 7], &[3]).fits(&block([0, 1, 7], &[3])), "nobody's character");
    assert!(!setup(&[0, NOBODY, 2], &[3]).fits(&block([0, NOBODY, 2], &[3])), "a gap");
    assert!(!setup(&[0, 1, 2], &[3]).fits(&good[1..]), "a short block");
    assert!(Setup { flags: REVIVES, ..setup(&[0, 1, 2], &[3]) }.fits(&good));
    assert!(!Setup { flags: 2, ..setup(&[0, 1, 2], &[3]) }.fits(&good), "a later version's");
    assert!(!Setup { given: 0x80, ..setup(&[0, 1, 2], &[3]) }.fits(&good));
}

/// The desktop mod's `docs/pvp-vectors.json`, "result": able, fled, who left, whose Flee, and the result.
#[test]
fn every_end_is_the_desktop_mods() {
    use Outcome::{AForfeits, AWins, BForfeits, BWins, Draw, None as Goes};
    type Case = (&'static [u32], &'static [u32], Option<Team>, u32, Outcome);
    const ALL: &[u32] = &[0, 1, 2, 3, 4, 5];
    let cases: [Case; 13] = [
        (&[0, 3], &[], None, 0xff, Goes),
        (&[0, 1], &[], None, 0xff, AWins),
        (&[4], &[], None, 0xff, BWins),
        (&[], &[], None, 0xff, Draw),
        (&[0, 1, 2], &[], Some(Team::A), 0xff, AForfeits),
        (&[0, 3], &[], Some(Team::B), 0xff, BForfeits),
        (ALL, &[5], None, 0xff, BForfeits),
        (ALL, &[0], None, 0xff, AForfeits),
        (&[], ALL, None, 0xff, Draw),
        (&[], ALL, None, 3, BForfeits),
        (&[], ALL, None, 2, AForfeits),
        (&[], ALL, None, 20, Draw),
        (&[0, 1, 2, 4, 5], &[3], None, 0, BForfeits),
    ];
    let setup = setup(&[0, 1, 2], &[3, 4, 5]);
    for (k, (able, fled, forfeit, turn, want)) in cases.into_iter().enumerate() {
        let stands = (0..0x1f).map(|actor| Stand { actor, able: able.contains(&actor), fled: fled.contains(&actor) });
        assert_eq!(outcome(&setup, forfeit, turn, stands), want, "case {k}");
    }
}

/// The desktop mod's `docs/pvp-vectors.json`, "hash".
#[test]
fn a_turns_hash_is_the_desktop_mods() {
    let bag = |first: u16, counts: [u8; 5]| {
        let mut b = [0u8; BAG];
        for (k, id) in b[..ITEM_IDS_LEN].as_chunks_mut::<2>().0.iter_mut().enumerate() {
            *id = if k < 5 { first + k as u16 } else { 0xff }.to_le_bytes();
        }
        b[ITEM_IDS_LEN..][..5].copy_from_slice(&counts);
        b
    };
    let mut start = block([0, 1, 2], &[3]);
    let bag_a = bag(0x2001, [1, 4, 7, 10, 13]);
    start[ITEM_IDS..][..ITEM_IDS_LEN].copy_from_slice(&bag_a[..ITEM_IDS_LEN]);
    start[ITEM_COUNTS..][..BAG - ITEM_IDS_LEN].copy_from_slice(&bag_a[ITEM_IDS_LEN..]);
    let mut run = Run::new(Setup { bag_b: bag(0x2002, [2, 5, 8, 11, 14]), ..setup(&[0, 1, 2], &[3]) }, &start);
    let stats = [[0x0a, 0x14, 0x1e, 0x28, 0x32, 0x3c, 0x46, 0x50], [1, 2, 3, 4, 5, 6, 7, 8]];
    for (forfeit, want) in [(Some(Team::A), 558_229_200), (Some(Team::B), 575_006_819), (None, 608_562_057)] {
        run.forfeit = forfeit;
        assert_eq!(run.hash(0x1234_5678, &stats), want, "{forfeit:?}");
    }
}

fn nothing(_: &mut Exec, _: &Args) -> Ret {
    Ret::eax(0)
}

/// For a test's game without them: the functions hooked for a duel, which do nothing.
pub(in super::super) fn register_game(table: &mut Table) {
    for at in HOOKS.into_iter().map(|h| h.0).chain(weapon_slots::hooked()) {
        if table.get(at).is_none() {
            table.register(at, Entry { name: "test_duel", conv: Conv::Cdecl, words: 4, port: Port::Exec(nothing) });
        }
    }
}

/// Shows and hides a model as the two requests do: a byte each.
fn shown<const AT: u32>(e: &mut Exec, args: &Args) -> Ret {
    let a = ms_get_chr(&e.mem(), args.arg(Conv::Cdecl, 0));
    e.mem().write(a + AT, args.arg(Conv::Cdecl, 1) as u8);
    Ret::eax(0)
}

/// `MsSetRamChrData` as it leaves the battle for the duel: team A in place, the others in the reserve, one monster; and
/// `MsSetRamChr` run for every character.
fn set_up(e: &mut Exec, _: &Args) -> Ret {
    let lists: [u8; 20] = e.mem().read(SAVE_BLOCK + IN_PARTY as u32);
    let mut party = [NOBODY; 7];
    party[..3].copy_from_slice(&lists[..3]);
    PARTY.set(&mut e.mem(), party);
    e.mem().write(RESERVE, <[u8; 17]>::try_from(&lists[3..]).unwrap());
    for i in 0..0x1f {
        let (mut mem, a) = (e.mem(), ACTORS + ACTOR_SIZE * i);
        let place = lists[..3].iter().position(|&c| u32::from(c) == i);
        mem.write_bytes(a, &[0; ACTOR_SIZE as usize]);
        mem.write(a + ID, if i < 0x14 { i as u16 } else { 0xffff });
        mem.write(a + PLACES[0], [2u8, 3, place.unwrap_or(0) as u8]);
        for o in [IN_BATTLE, IN_PLACE] {
            mem.write(a + o, u8::from(place.is_some() || i == 0x14));
        }
        for o in [LIVE as u32, ACTIVE] {
            mem.write(a + o, u8::from(i < 7 || i == 0x14));
        }
        mem.write(a + HP, 100i32);
        mem.write(a + 0x6d4, 0xffu8);
    }
    e.mem().write(ACTORS + ACTOR_SIZE * 0x14 + ID, 0x1000u16);
    for i in 0..7 {
        e.call_cdecl(MS_SET_RAM_CHR, &[0, i]).unwrap();
    }
    Ret::eax(0)
}

/// An actor copies the save's shared commands.
fn set_up_one(e: &mut Exec, args: &Args) -> Ret {
    let shared: [u8; SHARED_LEN] = e.mem().read(SAVE_BLOCK + SHARED as u32);
    e.mem().write(ACTORS + ACTOR_SIZE * args.arg(Conv::Cdecl, 1) + 0x670, shared);
    Ret::eax(0)
}

const FRONT: [[f32; 4]; 3] = [[30.0, 0.0, -7.0, 1.0], [0.0, 1.0, -28.0, 1.0], [-26.0, 0.0, -31.0, 1.0]];
const OUT: [[f32; 4]; 3] = [[60.0, 0.0, -90.0, 1.0], [0.0, 0.0, -99.0, 1.0], [-50.0, 2.0, -95.0, 1.0]];
const FOES: [[f32; 4]; 2] = [[4.0, 0.0, 40.0, 1.0], [-2.0, 0.0, 50.0, 1.0]];

/// The game's functions with the duel's hooks: the field, the party 0, 1, 2 with 3 to 6 behind, and a stage of three
/// groups of places, of which the third is the battle's.
fn game() -> Exec {
    game_with(true)
}

/// The same, or without any hook of the duel's: the game as it is.
fn game_with(hooks: bool) -> Exec {
    let mut table = ffx_host::ports::ported();
    for (at, words, port) in [
        (MS_SET_RAM_CHR_DATA, 0, set_up as fn(&mut Exec, &Args) -> Ret),
        (MS_SET_RAM_CHR, 2, set_up_one),
        (BATTLE_EXE, 4, nothing),
        (BATTLE_PROCESS, 0, nothing),
        // the game's own needs the C runtime's arc tangent
        (MS_CALC_CHR_DIR_ALL, 0, nothing),
        (SET_BTL_ACTIVE_CHR, 1, nothing),
        (crate::hidden::ANIMATE, 0, nothing),
        (SET_CHR_VISIBLE, 2, shown::<0x18>),
        (SET_CHR_VISIBLE_APPEAR, 2, shown::<0x17>),
        // `MsGetSaveWindow(i, window, &count)`: everyone in the battle's party is in the first list
        (0x0078_5410, 3, |e, args| {
            let six = args.arg(Conv::Cdecl, 1) == 9;
            e.mem().write(args.arg(Conv::Cdecl, 2), if six { 7u32 } else { 0 });
            let party = PARTY.get(&e.mem()).map(u16::from);
            e.mem().write(TABLES, party);
            Ret::eax(TABLES)
        }),
    ] {
        table.register(at, Entry { name: "test_duel_game", conv: Conv::Cdecl, words, port: Port::Exec(port) });
    }
    if hooks {
        register(&mut table);
    }
    let e = crate::test_support::test_exec(table);
    let mut mem = e.mem();
    CHR_TOP.set(&mut mem, ACTORS);
    mem.write_bytes(SAVE_BLOCK, &block([0, 1, 2], &[3, 4, 5, 6]));
    mem.write(SAVE_BLOCK + SHARED as u32, [0xa0u8; SHARED_LEN]);
    read_file(&mut mem);
    // four commands, each of which groups its targets by its number
    ffx_kernel::bridge::COMMAND.set(&mut mem, COMMANDS);
    mem.write(COMMANDS, 1u16);
    mem.write(COMMANDS + 8, [0u16, 3, 0x60, 0]);
    mem.write(COMMANDS + 0x10, 0x20u32);
    (0..4u32).for_each(|k| mem.write(COMMANDS + 0x20 + 0x60 * k + 0x1a, 4 * k as u16));
    mem.write(ESCAPE_RULE, 1u8);
    STATUS.set(&mut mem, 0x0a);
    e
}

/// The stage's file, which the game reads anew for each battle.
fn read_file(mem: &mut impl Mem) {
    POS_FILE.set(mem, FILE);
    mem.write(FILE, [0u8, 3]);
    let record = FILE + 2 * 0x60;
    mem.write(record + 4, [3u8, 0, 2]);
    for (at, o, points) in [(0x10, 0x400u32, &FRONT[..]), (0x14, 0x500, &OUT), (0x20, 0x600, &FOES)] {
        mem.write(record + at, o);
        points.iter().zip(0u32..).for_each(|(p, k)| mem.write(FILE + o + 16 * k, p.map(f32::to_bits)));
    }
}

fn call(e: &mut Exec, at: u32, words: &[u32]) -> u32 {
    let r = e.call_cdecl(at, words);
    assert!(e.stopped().is_none(), "{at:#x} stopped: {:?}", e.stopped());
    r.unwrap()
}

/// 0, 1 and 2 against 3, 4 and 5, loaded.
fn duel(e: &mut Exec) {
    let block = block([0, 1, 2], &[3, 4, 5, 6]);
    begin(e, Run::new(setup(&[0, 1, 2], &[3, 4, 5]), &block), 0);
    call(e, MS_SET_RAM_CHR_DATA, &[]);
}

fn actor<T: ffx_bridge::Value>(e: &Exec, i: u32, o: u32) -> T {
    e.mem().read(ACTORS + ACTOR_SIZE * i + o)
}

fn put(e: &Exec, i: u32, o: u32, v: impl ffx_bridge::Value) {
    e.mem().write(ACTORS + ACTOR_SIZE * i + o, v);
}

/// A place as any part of the game asks for it.
fn point(e: &mut Exec, kind: u32, index: u32) -> Option<[f32; 4]> {
    e.mem().write(VEC, [0u32; 4]);
    let r = call(e, BTL_GET_POS, &[0, 0, 2, kind, index, VEC]);
    (r != u32::MAX).then(|| e.mem().read::<[u32; 4]>(VEC).map(f32::from_bits))
}

#[test]
fn six_stand_on_a_stage_for_three() {
    let _one = fresh();
    let mut e = game();
    let places = |e: &mut Exec, kind| (0..7).map_while(|k| point(e, kind, k)).collect::<Vec<_>>();
    assert_eq!((places(&mut e, 3), places(&mut e, 6)), (FRONT.to_vec(), OUT.to_vec()));
    duel(&mut e);
    assert_eq!(status(), Status { stage: 2, result: 0, forfeit: 3, hidden: 1 << 0x14 });
    assert_eq!(PARTY.get(&e.mem()), [0, 1, 2, 3, 4, 5, NOBODY]);
    let mut reserve = [NOBODY; 17];
    reserve[3] = 6;
    assert_eq!(e.mem().read::<[u8; 17]>(RESERVE), reserve);
    for (i, k) in (0..6).zip(0u8..) {
        for o in if k < 3 { &PLACES[..1] } else { &PLACES[..] } {
            assert_eq!(actor::<[u8; 3]>(&e, i, *o), [2, 3, k], "actor {i} {o:#x}");
        }
        assert_eq!([IN_PLACE, IN_BATTLE].map(|o| actor::<u8>(&e, i, o)), [1, 1], "actor {i}");
        let shared = if k < 3 { 0xa0 } else { 0xb0 };
        assert_eq!(actor::<[u8; SHARED_LEN]>(&e, i, 0x670), [shared; SHARED_LEN], "its team's commands: {i}");
    }
    assert_eq!(actor::<u8>(&e, 6, IN_BATTLE), 0);
    assert_eq!(e.mem().read::<[u8; SHARED_LEN]>(SAVE_BLOCK + SHARED as u32), [0xa0; SHARED_LEN], "the save's own again");
    // the middle: x (4/3 + 1) / 2, z (-22 + 45) / 2
    let (mx, mz) = ((4.0f32 / 3.0 + 1.0) / 2.0, 11.5f32);
    let six = |of: [[f32; 4]; 3]| {
        let far = of.map(|[x, y, z, w]| [2.0 * mx - x, y, 2.0 * mz - z, w]);
        [of, far].concat()
    };
    assert_eq!((places(&mut e, 3), places(&mut e, 6)), (six(FRONT), six(OUT)));
    assert_eq!(places(&mut e, 5), FOES, "the monsters' stay");
    // everyone looks at the middle of the other three
    call(&mut e, MS_CALC_CHR_DIR_ALL, &[]);
    let centre = |of: &[[f32; 4]]| [0, 2].map(|c| of.iter().map(|p| p[c]).sum::<f32>() / 3.0);
    let all = six(FRONT);
    for i in 0..6 {
        let (me, them) = (all[i], centre(if i < 3 { &all[3..] } else { &all[..3] }));
        let angle = (them[1] - me[2]).atan2(them[0] - me[0]);
        for o in FACINGS {
            assert_eq!(f32::from_bits(actor(&e, i as u32, o)), angle, "actor {i} {o:#x}");
        }
    }
    // the monster
    let gone = |e: &Exec| [IN_BATTLE, NO_APPEAR, 0x18, 0x17].map(|o| actor::<u8>(e, 0x14, o));
    assert_eq!(gone(&e), [0, 1, 0, 0]);
    // over: the rule goes back, and the next battle is the game's own
    assert_eq!(e.mem().read::<u8>(ESCAPE_RULE), ALWAYS);
    STATUS.set(&mut e.mem(), 0);
    call(&mut e, crate::hidden::ANIMATE, &[]);
    assert_eq!((e.mem().read::<u8>(ESCAPE_RULE), status().stage, on()), (1, 3, false));
}

#[test]
fn a_stage_that_cannot_hold_six_ends_the_duel() {
    let _one = fresh();
    for (at, v) in [(FILE + 2 * 0x60 + 4, 2u8), (FILE + 2 * 0x60 + 6, 0), (FILE + 1, 2), (FILE, 1), (UNDERWATER_AT, 1)] {
        let mut e = game();
        e.mem().write(at, v);
        duel(&mut e);
        assert_eq!((status().stage, PARTY.get(&e.mem())[3], e.mem().read::<u8>(ESCAPE_RULE)), (1, NOBODY, 1), "{at:#x}");
        assert_eq!(call(&mut e, MS_GET_BATTLE_END_STATUS, &[]), 2, "{at:#x}");
        assert_eq!(status().result, Outcome::Draw as u32);
        over(&mut e);
    }
}
const UNDERWATER_AT: u32 = 0x0112_c9ce;

#[test]
fn a_duels_windows_have_the_own_team_and_the_other() {
    let _one = fresh();
    let mut e = game();
    let lists = |e: &mut Exec, actor: u32| {
        e.mem().write(WINDOW_ACTOR, actor as i16);
        call(e, CTRL_CHR_NUM, &[]);
        LISTS.map(|at| {
            let n: i32 = e.mem().read(at);
            e.mem().read::<[u16; LISTED]>(at + 4)[..n as usize].to_vec()
        })
    };
    // the masks are made of the lists, and the groups of both
    let masks = |e: &mut Exec, actor: u8, mode: u16| {
        let mut mem = e.mem();
        mem.write(MASKS, [0u32; 3]);
        mem.write(COMMAND_ACTOR, [u16::from(actor), 0x3000 + mode]);
        let n = call(e, MAKE_TARGET_LIST_BIT, &[]);
        let masks: [u32; 3] = e.mem().read(MASKS);
        assert_eq!((masks[2], n), (masks[0] | masks[1], (masks[0] | masks[1]).count_ones()));
        call(e, MAKE_TARGET_GROUP_BIT, &[]);
        let groups: [u32; 28] = e.mem().read(GROUPS);
        let groups: Vec<_> = groups.into_iter().enumerate().filter(|g| g.1 != 0).collect();
        ([masks[0], masks[1]], groups)
    };
    // without a duel: one side of three
    call(&mut e, MS_SET_RAM_CHR_DATA, &[]);
    assert_eq!(lists(&mut e, 0), [vec![0, 1, 2], vec![]]);
    assert_eq!(masks(&mut e, 0, 1), ([7, 0], vec![(0, 7)]));
    duel(&mut e);
    for (actor, own, other) in [(1, [0, 1, 2], [3, 4, 5]), (4, [3, 4, 5], [0, 1, 2])] {
        let bits = |of: [u16; 3]| of.into_iter().fold(0u32, |m, i| m | 1 << i);
        assert_eq!(lists(&mut e, actor), [own.to_vec(), other.to_vec()], "actor {actor}");
        let sides = [bits(own), bits(other)];
        assert_eq!(masks(&mut e, actor as u8, 1), (sides, vec![(0, sides[0]), (20, sides[1])]), "actor {actor}: groups");
        assert_eq!(masks(&mut e, actor as u8, 2).1, [(0, sides[0]), (20, sides[1])], "actor {actor}: all");
        let each: Vec<_> = (0..6).map(|i| (i, 1 << i)).collect();
        assert_eq!(masks(&mut e, actor as u8, 0).1, each, "actor {actor}: one");
        assert_eq!(super::sides(actor), Some(sides));
    }
    // no window, or nobody's: the game's own
    for actor in [0xff, 6, 0x14] {
        assert_eq!(lists(&mut e, actor), [(0..6).collect(), vec![]], "{actor:#x}");
        assert_eq!(super::sides(actor), None);
    }
}

#[test]
fn whoever_asks_for_the_monsters_gets_the_other_team() {
    let _one = fresh();
    let mut e = game();
    duel(&mut e);
    let bits = |e: &mut Exec, asks: u32, selector: u32| call(e, MS_GET_CHR_BIT, &[asks, selector, 0, 0]);
    for (asks, own, other) in [(0, 0x07, 0x38), (5, 0x38, 0x07), (0x105, 0x38, 0x07)] {
        assert_eq!([THE_PARTY, THE_MONSTERS].map(|s| bits(&mut e, asks, s)), [own, other], "{asks:#x}");
    }
    // who is out of the battle, or fled
    put(&e, 1, IN_BATTLE, 0u8);
    put(&e, 3, FLED, 1u8);
    assert_eq!([THE_PARTY, THE_MONSTERS].map(|s| bits(&mut e, 0, s)), [0x05, 0x30]);
    // the hidden monster asks as the game's monsters do, and other selectors are the game's
    assert_eq!([THE_PARTY, THE_MONSTERS].map(|s| bits(&mut e, 0x14, s)), [0x35, 0]);
    assert_eq!(bits(&mut e, 0, 2), 1 << 2);
    // the game's own callers: `MsGetCursorTarget`, for a command that reaches the KO'd too
    let command = TABLES + 0x200;
    e.mem().write(command + 0x1a, 0xc40u16);
    for i in 0..6 {
        put(&e, i, 0xdd9, 1u8);
        put(&e, i, 0xdd4, 1u8);
    }
    let cursor = |e: &mut Exec, chr| call(e, 0x0079_9820, &[chr, THE_MONSTERS, command, 0]);
    let of = [cursor(&mut e, 0), cursor(&mut e, 4)];
    over(&mut e);
    let native = cursor(&mut e, 0);
    assert_eq!((of[0] & !0x30, of[1] & !0x05, native), (0, 0, 0), "{of:x?}");
}

#[test]
fn a_duel_ends_when_a_side_is_out() {
    let _one = fresh();
    let mut e = game();
    let ask = |e: &mut Exec| (call(e, MS_GET_BATTLE_END_STATUS, &[]), END_FORCED.get(&e.mem()), status().result);
    let begin = |e: &mut Exec| {
        END_FORCED.set(&mut e.mem(), 0);
        read_file(&mut e.mem());
        duel(e);
    };
    // the game's own word: no monster stands, so it is won
    duel(&mut e);
    over(&mut e);
    assert_ne!(ask(&mut e).0, 0);
    begin(&mut e);
    assert_eq!(ask(&mut e), (0, 0, 0), "both stand");
    (3..6).for_each(|i| put(&e, i, HP, 0i32));
    assert_eq!(ask(&mut e), (2, 2, Outcome::AWins as u32));
    (3..6).for_each(|i| put(&e, i, HP, 1i32));
    assert_eq!(ask(&mut e), (2, 2, Outcome::AWins as u32), "decided");
    assert!(!forfeit(0), "too late");
    // each way not to be able to fight
    for (o, v) in [(IN_BATTLE, 0u8), (LIVE as u32, 0), (ACTIVE, 0), (KO, 1), (STONE, 1)] {
        begin(&mut e);
        (0..3).for_each(|i| put(&e, i, o, v));
        assert_eq!(ask(&mut e), (2, 2, Outcome::BWins as u32), "{o:#x}");
    }
    // an Escape, and a Flee, which is its actor's
    begin(&mut e);
    put(&e, 4, FLED, 1u8);
    assert_eq!(ask(&mut e), (2, 2, Outcome::BForfeits as u32));
    for (turn, result) in [(2, Outcome::AForfeits), (3, Outcome::BForfeits)] {
        begin(&mut e);
        TURN_ACTOR.set(&mut e.mem(), turn);
        (0..6).for_each(|i| put(&e, i, FLED, 1u8));
        assert_eq!(ask(&mut e), (2, 2, result as u32));
    }
    // a team that left, and a duel called off, before its load too
    for (who, result) in [(0, Outcome::AForfeits), (1, Outcome::BForfeits), (2, Outcome::Draw)] {
        begin(&mut e);
        assert!(!forfeit(3) && forfeit(who) && !forfeit(who));
        assert_eq!(ask(&mut e), (2, 2, result as u32));
        END_FORCED.set(&mut e.mem(), 0);
        super::begin(&mut e, Run::new(setup(&[0, 1, 2], &[3]), &block([0, 1, 2], &[3])), 0);
        assert_eq!(status().stage, 1);
        assert!(forfeit(who));
        assert_eq!(ask(&mut e), (2, 2, result as u32));
    }
    // a leave's end stays the game's own (`battle::leave_battle`)
    begin(&mut e);
    END_FORCED.set(&mut e.mem(), 3);
    assert_eq!(ask(&mut e), (3, 3, 0));
}

/// The game's own revival, as `MsDamageCheckDeath` leaves it: KO'd, its statuses gone, and the command on itself queued.
fn falls_with_auto_life(e: &Exec, i: u32) {
    for (o, v) in [(KO, 1u8), (IN_BATTLE, 0)] {
        put(e, i, o, v);
    }
    put(e, i, HP, 0i32);
    put(e, i, STATUSES, 0u16);
    queue(e, &[(i as u8, AUTO_LIFE_COMMAND)]);
}

/// The commands that are queued: whose, and which.
fn queue(e: &Exec, commands: &[(u8, u16)]) {
    let mut mem = e.mem();
    let base = COMMAND_CUE.ptr(&mem).addr;
    for (&(who, id), k) in commands.iter().zip(0u32..) {
        mem.write(base + CUE_SIZE * k, who);
        mem.write(base + CUE_SIZE * k + 8, id);
    }
    COMMAND_CUE_COUNT.set(&mut mem, commands.len() as i8);
}

fn duel_under(e: &mut Exec, flags: u8) {
    END_FORCED.set(&mut e.mem(), 0);
    queue(e, &[]);
    read_file(&mut e.mem());
    let block = block([0, 1, 2], &[3, 4, 5, 6]);
    begin(e, Run::new(Setup { flags, ..setup(&[0, 1, 2], &[3, 4, 5]) }, &block), 0);
    call(e, MS_SET_RAM_CHR_DATA, &[]);
}

#[test]
fn auto_life_keeps_a_team_in_the_duel_until_it_is_used_up() {
    let _one = fresh();
    let mut e = game();
    let ask = |e: &mut Exec| (call(e, MS_GET_BATTLE_END_STATUS, &[]), END_FORCED.get(&e.mem()), status().result);
    let out = |e: &Exec, i: u32| {
        put(e, i, HP, 0i32);
        put(e, i, KO, 1u8);
    };
    for (team, last, lost) in [([0u32, 1], 2u32, Outcome::BWins), ([3, 4], 5, Outcome::AWins)] {
        duel_under(&mut e, REVIVES);
        team.iter().for_each(|&i| out(&e, i));
        // between the blows of one command: no HP left, and not KO'd yet
        put(&e, last, HP, 0i32);
        put(&e, last, STATUSES, AUTO_LIFE);
        assert_eq!(ask(&mut e), (0, 0, 0), "{last} is still being hit");
        falls_with_auto_life(&e, last);
        assert_eq!(ask(&mut e), (0, 0, 0), "{last} comes back");
        // behind another's command too
        queue(&e, &[(last as u8 ^ 1, 0x3000), (last as u8, AUTO_LIFE_COMMAND)]);
        assert_eq!(ask(&mut e), (0, 0, 0), "{last} comes back after that");
        // `MsRelife`, then the end of its command
        put(&e, last, HP, 25i32);
        put(&e, last, KO, 0u8);
        put(&e, last, IN_BATTLE, 1u8);
        queue(&e, &[]);
        assert_eq!(ask(&mut e), (0, 0, 0), "{last} is back");
        out(&e, last);
        assert_eq!(ask(&mut e), (2, 2, lost as u32), "{last} has none left");
    }
}

/// The cue count is an `i8` the game caps at `0x3E`. A wild count must not walk the next globals. The id stays at `+8`.
#[test]
fn auto_life_does_not_walk_past_the_games_cue_cap() {
    let _one = fresh();
    let mut e = game();
    let ask = |e: &mut Exec| call(e, MS_GET_BATTLE_END_STATUS, &[]);
    duel_under(&mut e, REVIVES);
    (3..6).for_each(|i| {
        put(&e, i, HP, 0i32);
        put(&e, i, KO, 1u8);
        put(&e, i, IN_BATTLE, 0u8);
    });
    let base = COMMAND_CUE.ptr(&e.mem()).addr;
    e.mem().write(base + CUE_SIZE * 0x3d, 5u8);
    e.mem().write(base + CUE_SIZE * 0x3d + 8, AUTO_LIFE_COMMAND);
    COMMAND_CUE_COUNT.set(&mut e.mem(), 0x7f_i8);
    assert_eq!(ask(&mut e), 0, "index 0x3d is inside the cap, and the id is still at +8");
    e.mem().write(base + CUE_SIZE * 0x3d + 8, 1u16);
    e.mem().write(base + CUE_SIZE * 0x3e, 5u8);
    e.mem().write(base + CUE_SIZE * 0x3e + 8, AUTO_LIFE_COMMAND);
    assert_eq!(ask(&mut e), 2, "index 0x3e is past the cap");
    COMMAND_CUE_COUNT.set(&mut e.mem(), -1i8);
    assert_eq!(ask(&mut e), 2, "a negative count walks nothing");
}

/// A forfeit taken before the battle starts is kept by request number. A drop or a disarm does not lose it, and a
/// drop of another number does not clear it.
#[test]
fn a_forfeit_before_the_battle_survives_a_drop() {
    let _one = fresh();
    let mut e = game();
    let run = || Run::new(setup(&[0, 1, 2], &[3]), &block([0, 1, 2], &[3]));
    asked(7);
    assert!(forfeit(1));
    dropped(9);
    dropped(7);
    disarmed();
    begin(&mut e, run(), 7);
    assert_eq!(status().forfeit, 1);
    over(&mut e);

    asked(8);
    assert!(forfeit(0));
    disarmed();
    begin(&mut e, run(), 8);
    assert_eq!(status().forfeit, 0);
    over(&mut e);

    asked(11);
    assert!(forfeit(1));
    dropped(11);
    begin(&mut e, run(), 12);
    assert_eq!(status().forfeit, 3, "another number does not take it");
    over(&mut e);
    begin(&mut e, run(), 11);
    assert_eq!(status().forfeit, 1, "a drop of this number did not clear it");
}

#[test]
fn only_its_own_auto_life_keeps_an_actor_in_the_duel() {
    let _one = fresh();
    let mut e = game();
    let ask = |e: &mut Exec| (call(e, MS_GET_BATTLE_END_STATUS, &[]), status().result);
    let team_b_is_out = |e: &mut Exec, flags| {
        duel_under(e, flags);
        (3..6).for_each(|i| put(e, i, KO, 1u8));
    };
    // another's command, another's revival, and entries the queue no longer counts
    for queued in [&[(5u8, 0x3000u16)][..], &[(0, AUTO_LIFE_COMMAND)]] {
        team_b_is_out(&mut e, REVIVES);
        queue(&e, queued);
        assert_eq!(ask(&mut e), (2, Outcome::AWins as u32), "{queued:?}");
    }
    team_b_is_out(&mut e, REVIVES);
    queue(&e, &[(5, AUTO_LIFE_COMMAND)]);
    queue(&e, &[]);
    assert_eq!(ask(&mut e), (2, Outcome::AWins as u32), "nothing is queued");
    // a stone has HP and no revival
    duel_under(&mut e, REVIVES);
    (3..6).for_each(|i| put(&e, i, STONE, 1u8));
    put(&e, 5, STATUSES, AUTO_LIFE);
    assert_eq!(ask(&mut e), (2, Outcome::AWins as u32), "stone");
    // who leaves has left, whoever comes back
    duel_under(&mut e, REVIVES);
    falls_with_auto_life(&e, 5);
    put(&e, 5, FLED, 1u8);
    assert_eq!(ask(&mut e), (2, Outcome::BForfeits as u32));
    // both sides fall, and one comes back
    duel_under(&mut e, REVIVES);
    (0..5).for_each(|i| put(&e, i, KO, 1u8));
    falls_with_auto_life(&e, 5);
    assert_eq!(ask(&mut e), (2, Outcome::BWins as u32));
}

/// The desktop mod (and FFXU up to build 305) has decided the duel by then. Against one of those both games have to.
#[test]
fn without_the_rule_a_duel_ends_as_the_desktop_mods_does() {
    let _one = fresh();
    let mut e = game();
    duel_under(&mut e, 0);
    (3..5).for_each(|i| put(&e, i, KO, 1u8));
    falls_with_auto_life(&e, 5);
    assert_eq!((call(&mut e, MS_GET_BATTLE_END_STATUS, &[]), status().result), (2, Outcome::AWins as u32));
}

#[test]
fn the_monster_and_the_taken_commands_stay_away() {
    let _one = fresh();
    let mut e = game();
    duel(&mut e);
    /// `MsGetCommandUse(chr, command)`: not 0 when it cannot be used.
    const GET_COMMAND_USE: u32 = 0x0079_a5b0;
    let taken = |e: &mut Exec, i: u32| {
        let of = TAKEN.map(|c| call(e, GET_COMMAND_USE, &[i, c]) != 0);
        (of, call(e, GET_COMMAND_USE, &[i, 0x3003]) != 0)
    };
    for step in [BATTLE_PROCESS, SET_BTL_ACTIVE_CHR] {
        // the end of a command shows every model, and setting an actor up gives it everything
        (0..7).for_each(|i| put(&e, i, 0x690, [0u16; 0x18]));
        put(&e, 0x14, 0x17, [1u8, 1]);
        put(&e, 0x14, IN_BATTLE, 1u8);
        call(&mut e, step, &[0]);
        assert_eq!([IN_BATTLE, NO_APPEAR, 0x18, 0x17].map(|o| actor::<u8>(&e, 0x14, o)), [0, 1, 0, 0]);
        (0..6).for_each(|i| assert_eq!(taken(&mut e, i), ([true; 4], false), "actor {i}"));
        assert_eq!(taken(&mut e, 6), ([false; 4], false));
    }
}

/// A mod's auto-battle takes the other team for friends: it has no takeover while a duel runs, and has it back after.
#[test]
fn the_auto_battle_of_a_mod_stands_aside_in_a_duel() {
    use crate::autobattle::{override_active, set_override};
    let _one = fresh();
    let mut e = game();
    set_override(true);
    assert!(override_active());
    duel(&mut e);
    assert!(!override_active(), "in the duel");
    assert!(!crate::autobattle::submit(1, NOBODY, 0, 0, 0, 0));
    STATUS.set(&mut e.mem(), 0);
    call(&mut e, crate::hidden::ANIMATE, &[]);
    assert!(override_active(), "after it");
    set_override(false);
    assert!(!override_active());
}

/// The game's own auto-battle (F4) cannot be used from a duel's start to its end, also while it loads; the game's word
/// for a battle of its own is its own.
#[test]
fn the_games_auto_battle_is_off_in_a_duel() {
    let _one = fresh();
    let mut e = game();
    let can = |e: &mut Exec| call(e, CAN_USE_AUTO_BATTLE, &[]);
    assert_eq!(can(&mut e), 1, "a battle of the game's own");
    begin(&mut e, Run::new(setup(&[0, 1, 2], &[3, 4, 5]), &block([0, 1, 2], &[3, 4, 5, 6])), 0);
    assert_eq!(can(&mut e), 0, "as it loads");
    call(&mut e, MS_SET_RAM_CHR_DATA, &[]);
    assert_eq!(can(&mut e), 0, "in the duel");
    STATUS.set(&mut e.mem(), 0);
    call(&mut e, crate::hidden::ANIMATE, &[]);
    assert_eq!(can(&mut e), 1, "after it");
}

/// A second set-up in one duel: the player's escape rule is still the player's, and the places are the first ones.
#[test]
fn a_duel_is_set_up_once() {
    let _one = fresh();
    let mut e = game();
    duel(&mut e);
    let places = with(|r| r.places).unwrap();
    assert!(places != 0 && e.mem().read::<u8>(ESCAPE_RULE) == ALWAYS);
    call(&mut e, MS_SET_RAM_CHR_DATA, &[]);
    assert_eq!(with(|r| (r.places, r.escape_rule_was)), Some((places, Some(1))));
    over(&mut e);
    assert_eq!(e.mem().read::<u8>(ESCAPE_RULE), 1);
}

/// Without a duel every hook is the game's own function: the same answers, and the same memory after the same calls, in a
/// game without any of the hooks, in one with them, and in one with them after a duel.
#[test]
fn without_a_duel_nothing_is_touched() {
    let _one = fresh();
    let run = |hooks: bool, after_a_duel: bool| {
        if after_a_duel {
            let mut e = game();
            duel(&mut e);
            STATUS.set(&mut e.mem(), 0);
            call(&mut e, crate::hidden::ANIMATE, &[]);
            assert!(!on());
        }
        let mut e = game_with(hooks);
        call(&mut e, MS_SET_RAM_CHR_DATA, &[]);
        e.mem().write(WINDOW_ACTOR, 0i16);
        e.mem().write(COMMAND_ACTOR, [0u16, 0x3001]);
        let mut said: Vec<_> = [BATTLE_PROCESS, MS_CALC_CHR_DIR_ALL, CTRL_CHR_NUM, MAKE_TARGET_LIST_BIT]
            .into_iter()
            .chain([MAKE_TARGET_GROUP_BIT, MS_GET_BATTLE_END_STATUS, CAN_USE_AUTO_BATTLE])
            .map(|at| call(&mut e, at, &[]))
            .collect();
        said.extend([THE_PARTY, THE_MONSTERS].map(|s| call(&mut e, MS_GET_CHR_BIT, &[0, s, 0, 0])));
        let mut memory = vec![0u8; (ACTOR_SIZE * 0x1f) as usize];
        e.mem().read_bytes(ACTORS, &mut memory);
        let mut globals = vec![0u8; 0x3000];
        e.mem().read_bytes(0x0133_c900, &mut globals);
        (said, memory, globals, e.mem().read::<u8>(ESCAPE_RULE), PARTY.get(&e.mem()))
    };
    let a = run(false, false);
    assert!(a == run(true, false), "the hooks change something without a duel");
    assert!(a == run(true, true), "a duel that is over left something behind");
    assert_eq!((a.0[6], a.0[7], a.0[8]), (1, 0x7, 1 << 0x14), "auto-battle, the party, and the monster");
    assert_eq!((a.3, a.4), (1, [0, 1, 2, NOBODY, NOBODY, NOBODY, NOBODY]));
}
