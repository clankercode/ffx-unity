// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B612, mp-ai-stream).

//! The tests of [`super`]. The published answers are the multiplayer project's `parity-v2-vectors.json`, read where
//! it is: `FFXU_MP_VECTORS` is its folder, as for the tap's hash vectors. Without it those tests are skipped.

use serde_json::Value;

use super::*;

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
