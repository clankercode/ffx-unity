// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B612, mp-ai-stream).

//! The tests of [`super`]. The published answers are the multiplayer project's `parity-v2-vectors.json`, read where
//! it is: `FFXU_MP_VECTORS` is its folder, as for the tap's hash vectors. Without it those tests are skipped.

use ffx_battle::actor::bridge::CHR_TOP;
use ffx_battle::state::bridge::STATUS;
use ffx_host::exec::Exec;
use ffx_host::table::Table;
use ffx_script::vm::{bridge::run, stack};
use serde_json::Value;

use super::super::drive::tests::{end_battle, in_field, loading, steps};
use super::super::tests::{FIELDS, fresh};
use super::super::{
    BATTLE_END_CALLBACK, BATTLE_EXE, BRND, COMMAND_CUES, HASHED, LIVE, RAND_FIXED, RECORD, REGIST_INPUT_CUE, SLOTS,
    Start, Tail, arm, disarm, drive, go, hold, reset, start_into, state_hash, status,
};
use super::*;
use crate::battle_routes::{NATIVE_RANDOM, NATIVE_RANDOM16};

/// The published vectors, or `None` with the reason told.
fn vectors(what: &str) -> Option<Value> {
    let Some(dir) = std::env::var_os("FFXU_MP_VECTORS") else {
        eprintln!("skipped (no FFXU_MP_VECTORS, the folder of parity-v2-vectors.json): {what}");
        return None;
    };
    let path = std::path::Path::new(&dir).join("parity-v2-vectors.json");
    let text = match std::fs::read_to_string(&path) {
        Ok(text) => text,
        Err(why) => {
            eprintln!("skipped ({}: {why}): {what}", path.display());
            return None;
        }
    };
    Some(serde_json::from_str(&text).unwrap())
}

fn list<'a>(v: &'a Value, key: &str) -> &'a [Value] {
    let list = v[key].as_array().unwrap_or_else(|| panic!("no list {key}"));
    assert!(!list.is_empty(), "{key} is empty");
    list
}

fn word(v: &Value) -> u32 {
    u32::from_str_radix(v.as_str().unwrap(), 16).unwrap()
}

fn number(v: &Value) -> u32 {
    u32::try_from(v.as_u64().unwrap()).unwrap()
}

/// A script's integer argument.
fn argument(v: &Value) -> u32 {
    i32::try_from(v.as_i64().unwrap()).unwrap().cast_unsigned()
}

/// Worked out by a separate script (Python) from the written rule.
#[test]
fn the_stream_known_answers() {
    for (seed, want) in [
        (
            0x00c0_ffee,
            [
                (0x414b_43e9, 17385),
                (0x4005_a4cb, 42187),
                (0x14d3_9ae7, 39655),
                (0x8ea7_b832, 47154),
                (0xbc57_315e, 12638),
                (0x945a_d286, 53894),
            ],
        ),
        (
            0xfedc_ba98,
            [
                (0x1600_ea66, 60006),
                (0x5602_a93f, 43327),
                (0x5340_6bfe, 27646),
                (0xf7fa_9ec7, 40647),
                (0xad87_e135, 57653),
                (0x6129_eff6, 61430),
            ],
        ),
    ] {
        let mut s = Stream::new(seed);
        assert_eq!(want.map(|_| (s.random16(), s.state())), want.map(|(state, out)| (out, state)), "{seed:#x}");
    }
    let mut s = Stream::new(0x00c0_ffee);
    let asked = [6, 100, 0, -3, i32::MAX, 0x1_0000];
    assert_eq!(asked.map(|n: i32| s.random(n.cast_unsigned())), [1, 64, 0, 0, 65535, 53894]);
    assert_eq!(s.state(), 0x945a_d286, "a draw each, whatever was asked");
}

#[test]
fn the_stream_agrees_with_the_published_vectors() {
    let Some(doc) = vectors("the private stream") else { return };
    let mut checked = 0;
    for case in list(&doc, "random16") {
        let mut s = Stream::new(word(&case["seed"]));
        for (out, state) in list(case, "out").iter().zip(list(case, "state")) {
            assert_eq!((s.random16(), s.state()), (number(out), word(state)), "seed {}", case["seed"]);
            checked += 1;
        }
    }
    for case in list(&doc, "random") {
        let mut s = Stream::new(word(&case["seed"]));
        assert_eq!((s.random(argument(&case["n"])), s.state()), (number(&case["out"]), word(&case["state"])), "{case}");
        checked += 1;
    }
    let sequence = &doc["randomSequence"];
    let mut s = Stream::new(word(&sequence["seed"]));
    let answers = list(sequence, "out").iter().zip(list(sequence, "state"));
    for (n, (out, state)) in list(sequence, "n").iter().zip(answers) {
        assert_eq!((s.random(argument(n)), s.state()), (number(out), word(state)), "n {n}");
        checked += 1;
    }
    eprintln!("published private stream draws: {checked} equal");
    assert_eq!(checked, 8 * 16 + 14 + 6);
}

fn actors(v: &Value) -> Vec<Actor> {
    let one = |f: &Value| Actor {
        file: f["file"].as_bool().unwrap(),
        // -1: it has no such handler
        action: u8::try_from(f["action"].as_i64().unwrap()).ok(),
        workers: i8::try_from(f["base"].as_i64().unwrap()).unwrap(),
    };
    list(v, "files").iter().map(one).collect()
}

const fn monster(action: Option<u8>, workers: i8) -> Actor {
    Actor { file: true, action, workers }
}

const NOBODY: Actor = Actor { file: false, action: None, workers: 0 };
const BOTH: u32 = 3;

#[test]
fn a_files_blocks_and_workers_are_numbered_as_the_game_does() {
    let none = [None; MONSTERS as usize];
    assert_eq!(action_workers(&[]), none);
    assert_eq!(action_workers(&[NOBODY; 20]), none);
    // blocks go by files, workers by every actor before
    let some = [NOBODY, monster(Some(2), 5), NOBODY, monster(None, 3), Actor { workers: 4, ..NOBODY }, monster(Some(1), 2)];
    assert_eq!(action_workers(&some)[..4], [Some(2), None, Some(13), None]);
    // all eight monsters
    let full = [monster(Some(1), 4); MONSTERS as usize];
    assert_eq!(action_workers(&full), std::array::from_fn(|k| Some(4 * k as u32 + 1)));
    // the game reads the count signed
    assert_eq!(action_workers(&[monster(Some(0), 9), Actor { workers: -2, ..NOBODY }, monster(Some(3), 1)])[1], Some(10));
}

#[test]
fn only_the_worker_of_a_monsters_turn_draws_privately() {
    let actors = [NOBODY, monster(Some(1), 4), monster(None, 2), monster(Some(2), 3)];
    let ai = AiStream::new(BOTH, 0, &actors).unwrap();
    let private: Vec<(u8, u16)> =
        (0..=0xff).flat_map(|ae| (0..64).map(move |index| (ae, index))).filter(|&(ae, index)| ai.draws(ae, index)).collect();
    assert_eq!(private, [(0x03, 1), (0x23, 8)], "one worker of each file that takes turns, of manager 3");
}

#[test]
fn the_stream_needs_both_parity_rules() {
    let with = |rules| AiStream::new(rules, 7, &[]).is_some();
    assert_eq!([0, 1, 2, 3, 0x81, 0x82, 0x83, 0xc3].map(with), [false, false, false, true, false, false, true, true]);
}

#[test]
fn who_draws_agrees_with_the_published_vectors() {
    let Some(doc) = vectors("who draws from the private stream") else { return };
    let (mut blocks, mut draws) = (0, 0);
    for case in list(&doc, "actionWorkers") {
        let found = action_workers(&actors(case));
        for (block, want) in case["workers"].as_object().unwrap() {
            let want = u32::try_from(want.as_i64().unwrap()).ok();
            assert_eq!(found[block.parse::<usize>().unwrap()], want, "{}: block {block}", case["name"]);
            blocks += 1;
        }
    }
    for case in list(&doc, "drawTest") {
        let on = |key: &str| case[key].as_bool().unwrap();
        let rules = if on("v2") { BOTH } else { u32::from(RULE_PARITY_V1) };
        // before the restore and after the end there is no stream
        let ai = on("open").then(|| AiStream::new(rules, 0, &actors(case))).flatten();
        let (ae, index) = (word(&case["ae"]) as u8, number(&case["index"]) as u16);
        assert_eq!(ai.is_some_and(|ai| ai.draws(ae, index)), on("private"), "{}", case["name"]);
        draws += 1;
    }
    eprintln!("published workers: {blocks} blocks and {draws} draws equal");
    assert_eq!((blocks, draws), (15, 18));
}

// ---- the hooks, on the test game with the game's own natives

/// `brnd(index)` and its tables' entries for generator 2.
const GAME_BRND: u32 = 0x0079_88f0;
const GAME_MULTIPLIER: u32 = 0x00c4_2210;
const GAME_XOR: u32 = 0x00c4_231c;
/// The test game's native table, script stack, workers and monster files.
const NATIVES: u32 = FIELDS + 0x5_0000;
const STACK: u32 = FIELDS + 0x5_4000;
const WORKER: u32 = FIELDS + 0x5_5000;
const FILES: u32 = FIELDS + 0x5_6000;

/// The game's own two natives, what runs them and what they draw with.
pub(in super::super) fn register_game(table: &mut Table) {
    let ported = ffx_host::ports::ported();
    for at in [run::FINISH_NATIVE, NATIVE_RANDOM, NATIVE_RANDOM16, GAME_BRND] {
        table.register(at, *ported.get(at).unwrap_or_else(|| panic!("no port at {at:#x}")));
    }
}

fn actor_at(e: &Exec, slot: u32) -> u32 {
    CHR_TOP.get(&e.mem()) + slot * ffx_battle::actor::ACTOR_SIZE
}

/// Monster `k` gets a file of `workers` workers, of which `action` takes its turns.
fn put_monster(e: &Exec, k: u32, action: Option<u8>, workers: u8) {
    let (a, file) = (actor_at(e, 0x14 + k), FILES + 0x100 * k);
    let mut mem = e.mem();
    mem.write(a + 0x48, file);
    mem.write(a + 0xf7c, file);
    mem.write(a + 0xdf6, workers);
    // the handlers: a count of workers and of signals, a record's number for each signal, and the records
    let signals = 0x3eu8;
    mem.write(file, [workers, signals]);
    mem.write_bytes(file + 2, &[0xff; 0x3e]);
    if let Some(action) = action {
        mem.write(file + 2 + 0x3d, 0u8);
        mem.write(file + 0x40, [action, 0]);
        // where its entries are: none
        mem.write(file + 0x42, 0x60u16);
        mem.write(file + 0x60, 0u16);
    }
}

/// Red Element, Raptor and Lamashtu as the desktop game loads them for kino01_00, behind a party whose weapons are in.
fn put_monsters(e: &Exec) {
    for party in 0..3 {
        e.mem().write(actor_at(e, party) + 0x48, 0x1234_5670u32);
    }
    put_monster(e, 0, Some(1), 4);
    put_monster(e, 1, Some(0), 2);
    put_monster(e, 2, Some(1), 3);
    ffx_battle::atel::bridge::CHR_SCRIPTS.set(&mut e.mem(), 1);
}

/// A worker (its `+0xae`, its index) runs a script's random: its answer, once the native's argument is off the stack.
fn ask(e: &mut Exec, (ae, index): (u8, u16), native: u32, n: u32) -> u32 {
    const ID: u32 = 0xa6;
    let mut mem = e.mem();
    run::NATIVE_TABLES.set(&mut mem, NATIVES);
    mem.write(NATIVES + (ID << 4) + 0xc, native);
    mem.write(GAME_MULTIPLIER, MULTIPLIER);
    mem.write(GAME_XOR, XOR);
    mem.write(WORKER + 0xae, ae);
    mem.write(WORKER + 0x2e, index);
    let words = u32::from(native == NATIVE_RANDOM);
    // one more word below, which no native may take
    mem.write(STACK + stack::DEPTH, 1 + words);
    mem.write(STACK + stack::VALUES, [0x5a5a_5a5a, n]);
    mem.write(STACK + stack::KINDS, [stack::INT; 2]);
    e.call_cdecl(run::FINISH_NATIVE, &[ID, WORKER, WORKER + 0x100, STACK]).unwrap();
    let mem = e.mem();
    assert_eq!((mem.read::<u32>(STACK + stack::DEPTH), mem.read::<u32>(STACK + stack::VALUES)), (2, 0x5a5a_5a5a));
    mem.read(STACK + stack::VALUES + 4)
}

fn game_word(e: &Exec) -> u32 {
    e.mem().read(BRND + 8)
}

/// Lamashtu's turn, its idle motions, and a worker of the battle's own script.
const TURN: (u8, u16) = (0x23, 7);
const IDLE: (u8, u16) = (0x23, 8);
const CAMERA: (u8, u16) = (0x22, 7);

/// A driven battle under `rules`, begun; its Start.
fn begun(e: &mut Exec, rules: u32) -> Start {
    let s = loading(e, rules);
    put_monsters(e);
    e.mem().write(BRND + 8, 0x0bad_0badu32);
    assert!(go());
    steps(e, 3);
    assert_eq!(STATUS.get(&e.mem()), 1);
    s
}

/// Whether Lamashtu's turn draws from the private word; the game's own then stands still.
fn private(e: &mut Exec) -> bool {
    let before = game_word(e);
    ask(e, TURN, NATIVE_RANDOM16, 0);
    game_word(e) == before
}

#[test]
fn a_driven_battles_monsters_draw_from_its_starts_word() {
    let _one = fresh();
    let mut e = in_field();
    assert!(arm(0));
    let s = begun(&mut e, BOTH);
    // the game's word and the monsters' begin alike and go their own ways
    let (mut ours, mut games) = (Stream::new(s.brnd[2]), Stream::new(s.brnd[2]));
    assert_eq!(game_word(&e), games.state(), "the restore");
    for round in 0..40 {
        assert_eq!(ask(&mut e, TURN, NATIVE_RANDOM16, 0), ours.random16(), "{round}");
        // a picture that draws more or less here than in another game
        for _ in 0..round % 3 {
            assert_eq!(ask(&mut e, IDLE, NATIVE_RANDOM16, 0), games.random16());
            assert_eq!(ask(&mut e, CAMERA, NATIVE_RANDOM, 9), games.random(9));
        }
        assert_eq!(ask(&mut e, TURN, NATIVE_RANDOM, round), ours.random(round));
        assert_eq!(game_word(&e), games.state());
    }
    assert_ne!(ours.state(), games.state());
}

#[test]
fn without_the_rule_every_draw_is_the_games() {
    let _one = fresh();
    let mut e = in_field();
    assert!(arm(0));
    for rules in [0, 0x01, 0x81] {
        begun(&mut e, rules);
        let mut games = Stream::new(game_word(&e));
        for n in 0..5 {
            assert_eq!(ask(&mut e, TURN, NATIVE_RANDOM16, 0), games.random16(), "rules {rules:#x}");
            assert_eq!(ask(&mut e, TURN, NATIVE_RANDOM, n * 50), games.random(n * 50));
        }
        assert_eq!(game_word(&e), games.state());
        end_battle(&mut e);
    }
}

#[test]
fn the_private_word_is_there_from_the_restore_to_the_end() {
    let _one = fresh();
    let mut e = in_field();
    assert!(arm(0));
    // the load, and the wait for Go
    loading(&mut e, BOTH);
    put_monsters(&e);
    steps(&mut e, 5);
    assert!(!private(&mut e), "before Go");
    drive::let_go(1);
    steps(&mut e, 3);
    assert_eq!(STATUS.get(&e.mem()), 1);
    assert!(!private(&mut e), "a held battle that was left is the game's own");
    end_battle(&mut e);
    type Way = fn(&mut Exec);
    let ways: [(&str, Way); 6] = [
        ("the game's end", |e| {
            e.call_cdecl(BATTLE_END_CALLBACK, &[1, 0, 0, 2]).unwrap();
        }),
        ("freed with no callback", end_battle),
        ("a battle started over it", |e| {
            e.call_cdecl(BATTLE_EXE, &[0, 6, 0, 0]).unwrap();
        }),
        ("disarmed", |_| disarm()),
        ("disarmed and armed", |_| {
            disarm();
            assert!(arm(0));
        }),
        ("the game stopped", |_| reset()),
    ];
    for (how, leave) in ways {
        assert!(arm(0));
        begun(&mut e, BOTH);
        assert!(private(&mut e), "{how}");
        leave(&mut e);
        assert!(!private(&mut e), "{how}: the stream outlived its battle");
        assert!(arm(0));
        end_battle(&mut e);
        // the next one starts from its own Start, and has the word only when its own rules say so
        begun(&mut e, 0x01);
        assert!(!private(&mut e), "{how}: the next battle's rules");
        end_battle(&mut e);
        let s = begun(&mut e, BOTH);
        assert_eq!(ask(&mut e, TURN, NATIVE_RANDOM16, 0), Stream::new(s.brnd[2]).random16(), "{how}: the next stream");
        end_battle(&mut e);
    }
}

#[test]
fn a_monster_that_fell_does_not_move_the_others() {
    let _one = fresh();
    let mut e = in_field();
    assert!(arm(0));
    begun(&mut e, BOTH);
    e.mem().write(actor_at(&e, 0x14) + 0x48, 0u32);
    assert!(private(&mut e));
}

#[test]
fn a_driven_start_takes_the_rule_only_with_parity_v1() {
    let _one = fresh();
    let with = |rules| drive::check(&Start { scene: 1, rules, ..Start::default() }, None, 0).is_ok();
    assert_eq!([0x01, 0x03, 0x83, 0xc3, 0x02, 0x82].map(with), [true, true, true, true, false, false]);
}

// ---- the state hash

/// A battle this game starts itself, held under the armed rules and let go; its Start. `word` is its `brnd[2]`.
fn hosted(e: &mut Exec, word: u32) -> Start {
    assert!(hold(true));
    e.mem().write(BRND + 8, word);
    e.call_cdecl(BATTLE_EXE, &[0, 6, 0, 0]).unwrap();
    steps(e, 3);
    assert!(go());
    steps(e, 3);
    assert_eq!(STATUS.get(&e.mem()), 1);
    start_into(None).unwrap()
}

/// The hash of a turn that is accepted now.
fn turn_hash(e: &mut Exec) -> u32 {
    let turn = status().turn;
    e.call_cdecl(REGIST_INPUT_CUE, &[3, 0, 1, 0]).unwrap();
    assert_eq!(status().turn, turn + 1);
    status().hash
}

/// The hash worked out from the test game's memory, with `word` for the stream.
fn hash_with(e: &Exec, rules: u8, word: u32) -> u32 {
    let mut records = vec![0; RECORD * SLOTS as usize];
    e.mem().read_bytes(CHR_TOP.get(&e.mem()), &mut records);
    let tail = Tail { rand_fixed: e.mem().read(RAND_FIXED), cues: e.mem().read(COMMAND_CUES), ai_stream: word };
    state_hash(&records, rules, tail)
}

#[test]
fn a_turns_hash_ends_with_the_private_word() {
    let _one = fresh();
    let mut e = in_field();
    assert!(arm(0));
    // a guest
    let mut ours = Stream::new(begun(&mut e, BOTH).brnd[2]);
    for _ in 0..4 {
        assert_eq!(turn_hash(&mut e), hash_with(&e, 3, ours.state()));
        // the picture's draws are not hashed, the monsters' are
        ask(&mut e, IDLE, NATIVE_RANDOM16, 0);
        assert_eq!(turn_hash(&mut e), hash_with(&e, 3, ours.state()));
        ask(&mut e, TURN, NATIVE_RANDOM16, 0);
        ours.random16();
    }
    end_battle(&mut e);
    // and its host
    assert!(arm(BOTH));
    let s = hosted(&mut e, 0x0123_4567);
    assert_eq!((s.rules, s.brnd[2]), (BOTH, 0x0123_4567));
    assert_eq!(turn_hash(&mut e), hash_with(&e, 3, 0x0123_4567));
    assert!(private(&mut e));
}

#[test]
fn a_battle_without_a_stream_never_says_it_has_one() {
    let _one = fresh();
    let mut e = in_field();
    assert!(arm(0));
    begun(&mut e, BOTH);
    end_battle(&mut e);
    // armed with the rule, but nobody holds the battle: nothing is restored, and the monsters draw as ever
    assert!(arm(BOTH) && hold(false));
    e.call_cdecl(BATTLE_EXE, &[0, 6, 0, 0]).unwrap();
    steps(&mut e, 3);
    assert_eq!(STATUS.get(&e.mem()), 1);
    assert_eq!(start_into(None).unwrap().rules, 0x01, "its Start does not carry the rule");
    assert!(!private(&mut e));
    assert_eq!(turn_hash(&mut e), hash_with(&e, 1, 0));
    end_battle(&mut e);
    // a held battle that was left is hashed without the word, too
    loading(&mut e, BOTH);
    steps(&mut e, 3);
    drive::let_go(1);
    steps(&mut e, 3);
    assert_eq!(turn_hash(&mut e), hash_with(&e, 1, 0));
}

#[test]
fn the_tap_takes_the_rule_only_with_parity_v1() {
    let _one = fresh();
    assert_eq!([0x03, 0x83, 0x02, 0x82, 0x23].map(arm), [true, true, false, false, false]);
}

/// Each published case as a turn of a battle: its actors, its tail and its stream in the test game's memory.
#[test]
fn a_battles_hash_agrees_with_the_published_vectors() {
    let Some(doc) = vectors("the hash of a battle's turn") else { return };
    let _one = fresh();
    let mut e = in_field();
    assert!(arm(0));
    begun(&mut e, BOTH);
    end_battle(&mut e);
    let (mut with, mut without) = (0, 0);
    for case in list(&doc, "battle_hash") {
        let v2 = case["v2"].as_bool().unwrap();
        assert!(arm(if v2 { BOTH } else { 1 }));
        hosted(&mut e, word(&case["ai_stream"]));
        let mut records = vec![0; RECORD * SLOTS as usize];
        for slot in list(case, "slots") {
            let at = RECORD * word(&slot["slot"]) as usize;
            records[at + LIVE] = 1;
            for (&(off, len), part) in HASHED.iter().zip(list(slot, "parts")) {
                let part = part.as_str().unwrap();
                assert_eq!(part.len(), 2 * len);
                for k in 0..len {
                    records[at + off + k] = u8::from_str_radix(&part[2 * k..2 * k + 2], 16).unwrap();
                }
            }
        }
        let mut mem = e.mem();
        mem.write_bytes(CHR_TOP.get(&mem), &records);
        mem.write(RAND_FIXED, word(&case["rand_fixed"]) as u16);
        mem.write(COMMAND_CUES, number(&case["cues"]) as u8);
        assert_eq!(turn_hash(&mut e), word(&case["hash"]), "{}", case["name"]);
        e.mem().write_bytes(CHR_TOP.get(&e.mem()), &vec![0; records.len()]);
        end_battle(&mut e);
        *if v2 { &mut with } else { &mut without } += 1;
    }
    eprintln!("published battle hashes played: {with} with the stream, {without} without, equal");
    assert!(with >= 6 && without >= 4);
}
