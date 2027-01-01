// SPDX-License-Identifier: MIT OR Apache-2.0

//! B205 (`fast-paths-verify`): the `Ch_CalcElement` branches no developer save reaches, proved on
//! live characters. With `FFXU_FAST_VERIFY=plant` the verify hook forces each rare input onto a
//! live character's real data (a given world matrix at `+0x10c`, a given element matrix at `+0xc8`
//! with and without uploads, a quaternion matrix at `+0xcc` with weights 1, 0.375 and 0, model 0x66
//! with the restore flag, model 0x206a's kept bones, and a game call that fails part way through),
//! runs the fast path, puts every span back, runs the game's own function on the same input and
//! compares every byte; then it puts the input back so the game plays on as it was. Crowded
//! Mushroom Rock Ridge (developer save 41) and a Besaid battle (developer save 7, battle 6).
//! Skipped without the game. Its own test binary: the host boots once per process.

mod fast_paths_common;

#[allow(unused_extern_crates)]
extern crate ffx_unity_core;

use fast_paths_common::{Booted, counts};

#[test]
fn the_planted_rare_branches_write_what_the_games_function_writes() {
    let Some(dir) = fast_paths_common::game_dir("fast_paths_planted") else {
        return;
    };
    assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    // SAFETY: set before the host starts any thread; this test binary has one test.
    unsafe {
        std::env::set_var("FFXU_FAST_VERIFY", "plant");
        std::env::set_var("FFXU_VIRTUAL_CLOCK", "1");
    }
    let b = Booted::boot(&dir, "fast-paths-planted");
    b.fast();
    assert!(b.devsave(41), "devsave 41: {}", b.state());
    let ran = b.play(200, 180);
    assert_eq!(b.stopped(), None);
    eprintln!("devsave 41 (kino02): {ran} updates");
    assert!(b.devsave(7), "devsave 7: {}", b.state());
    b.play(60, 60);
    assert!(b.battle(6));
    let ran = b.play(300, 180);
    assert_eq!(b.stopped(), None);
    eprintln!("battle 6 (bsil07): {ran} updates");
    let planted = counts("calc_element_planted");
    let natural = counts("calc_element");
    eprintln!("calc_element_planted {planted:?}");
    eprintln!("calc_element {natural:?}");
    for k in [
        "given_world", "given", "given_skip", "quat_1", "quat_half", "quat_0", "quat_skip", "restore_66",
        "restore_66_bone", "id_206a", "id_206a_kept", "fail_quat", "fail_restore",
    ] {
        assert!(planted[k] > 0, "never planted {k}: {planted:?}");
    }
    assert_eq!(planted["mismatches"], 0, "planted: {planted:?}");
    assert_eq!(natural["mismatches"], 0, "natural: {natural:?}");
    // and the other fast path's calls in this room and this battle (`fast_paths_verify.rs` has other rooms)
    let bounds = counts("skeleton_bounds");
    assert_eq!(bounds["mismatches"], 0, "{bounds:?}");
    assert!(bounds["checked"] > 2_000 && natural["checked"] > 2_000, "{bounds:?} {natural:?}");
    b.stop();
}
