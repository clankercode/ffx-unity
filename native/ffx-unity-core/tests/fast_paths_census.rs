// SPDX-License-Identifier: MIT OR Apache-2.0

//! B205 (`fast-paths-verify`): the fast paths' verify census, one developer save per area. Opt-in
//! (minutes of game time): runs only when `FFXU_FAST_CENSUS` lists the saves (`7,15,41` or
//! `7:bsil,15:klyt`; `b6` after a save adds battle 6 there), else returns at once. Each save loads,
//! plays `FFXU_FAST_CENSUS_UPDATES` updates (300) with `FFXU_FAST_VERIFY=1`, and its row (calls,
//! mismatches, fallbacks and the natural branch counts, per fast path) goes to stderr and, as
//! tab-separated text, to `FFXU_FAST_CENSUS_OUT` when set. Any mismatch fails the test after the
//! whole sweep. `tools/fast-paths-census.sh` runs it with one save per area.

mod fast_paths_common;

#[allow(unused_extern_crates)]
extern crate ffx_unity_core;

use std::io::Write as _;

use fast_paths_common::{Booted, counts, delta};

const BRANCHES: [&str; 12] = [
    "parent", "given_world", "own_world", "pitch", "elements", "given", "angles", "quat", "skip_upload",
    "uploads", "restore_66", "id_206a",
];

#[test]
fn census_one_save_per_area() {
    let Ok(list) = std::env::var("FFXU_FAST_CENSUS") else {
        eprintln!("the fast paths' census runs only with FFXU_FAST_CENSUS set (tools/fast-paths-census.sh)");
        return;
    };
    let Some(dir) = fast_paths_common::game_dir("fast_paths_census") else {
        return;
    };
    assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    let updates: i64 = std::env::var("FFXU_FAST_CENSUS_UPDATES").ok().and_then(|v| v.parse().ok()).unwrap_or(300);
    // SAFETY: set before the host starts any thread; this test binary has one test.
    unsafe { std::env::set_var("FFXU_FAST_VERIFY", "1") };
    let mut out = std::env::var_os("FFXU_FAST_CENSUS_OUT").map(|p| std::fs::File::create(p).unwrap());
    let header = format!(
        "save\tarea\tmap\tupdates\tcalc_checked\tcalc_mismatches\tcalc_fallbacks\t{}\tbounds_checked\tbounds_mismatches",
        BRANCHES.join("\t")
    );
    if let Some(f) = out.as_mut() {
        writeln!(f, "{header}").unwrap();
    }
    eprintln!("{header}");
    let b = Booted::boot(&dir, "fast-paths-census");
    b.fast();
    let mut bad = Vec::new();
    let mut stop_reason = None;
    for item in list.split(',').map(str::trim).filter(|s| !s.is_empty()) {
        let (save, area) = item.split_once(':').unwrap_or((item, ""));
        let (save, battle) = save.split_once('b').map_or((save, None), |(s, f)| (s, f.parse::<i64>().ok()));
        let save: i64 = save.parse().unwrap_or_else(|_| panic!("bad census item {item}"));
        let (ce0, sb0) = (counts("calc_element"), counts("skeleton_bounds"));
        let mut row_updates = 0;
        let loaded = b.devsave(save);
        let mut map = b.state()["map"].as_u64().unwrap_or(0);
        if loaded {
            row_updates = b.play(updates, 240);
            map = b.state()["map"].as_u64().unwrap_or(0);
            if let Some(field) = battle
                && b.battle(field)
            {
                row_updates += b.play(updates, 240);
            }
        }
        let ce = delta(&counts("calc_element"), &ce0);
        let sb = delta(&counts("skeleton_bounds"), &sb0);
        let area = if battle.is_some() { format!("{area}+battle") } else { area.to_owned() };
        // a host stop (an unported import, say) ends the sweep: this row says so, the rows so far stand
        let stopped = b.stopped();
        let row = format!(
            "{save}\t{area}\t{map}\t{}\t{}\t{}\t{}\t{}\t{}\t{}",
            match (&stopped, loaded) {
                (Some(_), _) => "stopped".to_owned(),
                (None, true) => row_updates.to_string(),
                (None, false) => "no-load".to_owned(),
            },
            ce["checked"],
            ce["mismatches"],
            ce["fallbacks"],
            BRANCHES.map(|k| ce[k].to_string()).join("\t"),
            sb["checked"],
            sb["mismatches"],
        );
        eprintln!("{row}");
        if let Some(f) = out.as_mut() {
            writeln!(f, "{row}").unwrap();
            f.flush().unwrap();
        }
        if ce["mismatches"] + sb["mismatches"] != 0 {
            bad.push(save);
        }
        if let Some(why) = stopped {
            eprintln!("census: the game stopped on save {save}: {why}");
            stop_reason = Some(format!("save {save}: {why}"));
            break;
        }
    }
    let ce = counts("calc_element");
    eprintln!("total calc_element {ce:?}");
    eprintln!("total skeleton_bounds {:?}", counts("skeleton_bounds"));
    assert!(bad.is_empty(), "mismatches on saves {bad:?}");
    if let Some(why) = stop_reason {
        // the last row says "stopped"; tools/fast-paths-census.sh goes on with the saves after it
        eprintln!("census: ended early, the game stopped on {why}");
        return;
    }
    b.stop();
}
