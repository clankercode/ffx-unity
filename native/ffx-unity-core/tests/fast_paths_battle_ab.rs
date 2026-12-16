// SPDX-License-Identifier: MIT OR Apache-2.0

//! Review of lane B195 (`cutscene-smooth`): a battle plays the same with the two native fast paths
//! (`skeleton_bounds`, `calc_element`) on and off. The test runs its own binary three times (one game per
//! process): fast paths on, on again (the control: how far the game repeats itself), and off
//! (`FFXU_FAST_SKELETON_BOUNDS=0`, `FFXU_FAST_CALC_ELEMENT=0`). Each child parks the game and steps it one update
//! at a time: developer save 7 (Besaid's beach), battle 6, the game's own auto-battle (F4). At every update it
//! records the battlers as the state API carries them (HP, MP, KO, CTB, the damage last dealt) and the game's
//! turn order (`ffxu_battle_view`). The parent asks that the three runs play the same events in the same order:
//! who acts, the turn order, every hit's damage and HP. Not update by update: a run may get an event further
//! than another in its 1800 updates; the shorter must be the longer's start. Skipped without `FFX_GAME_DIR`.
//!
//! Lane B222: the children run on ffx-host's virtual clock (`FFXU_VIRTUAL_CLOCK=1`, which the core reads at
//! start), so every update steps game time by exactly one frame whatever the host's load. On the real clock the
//! game's per-update time step follows the wall clock, and under load (85-140 on 32 cores) the control run
//! differed from the first event, or off differed from on at event 20 with on == control.
//! `FFXU_BATTLE_AB_REAL_CLOCK=1` gives the real-clock runs back.
//!
//! Lane B228 (what this test does not prove): the recorded events never read the bytes the fast paths write
//! (bone matrices, bounds), so planted faults in those bytes still pass here (checked in B222's review: calc_element
//! bone translation +50, skeleton bounds zeroed, calc_element skipped). This test proves the fast paths leave the
//! battle's logic alone. Byte-equality is the B205 census's job (`tools/fast-paths-census.sh`,
//! `fast_paths_census.rs`: every fast call run twice, bytes compared with the game's own function). The three faults
//! above, planted and run through the census on save 7 + battle 6 (300 updates): 5658, 3863 and 5539 mismatches
//! (unplanted: 0). A per-update CRC here would need a new native export for little more than the census gives.

use std::ffi::{CStr, CString, c_char};
use std::fmt::Write as _;
use std::path::{Path, PathBuf};
use std::process::Command;
use std::thread::sleep;
use std::time::{Duration, Instant};

use ffx_state::{StructSchema, Ty};

#[repr(C)]
struct Game {
    _private: [u8; 0],
}

#[repr(C)]
struct Buf {
    ptr: *const u8,
    len: u32,
}

#[allow(unused_extern_crates)]
extern crate ffx_unity_core;
unsafe extern "C" {
    fn ffxu_start(dir: *const c_char, documents: *const c_char, error: *mut c_char, cap: u32) -> *mut Game;
    fn ffxu_stop(g: *mut Game, timeout: f64) -> i32;
    fn ffxu_is_running(g: *mut Game) -> i32;
    fn ffxu_state(g: *mut Game, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_snapshot_update(g: *mut Game) -> i64;
    fn ffxu_snapshots(g: *mut Game, prev: *mut Buf, curr: *mut Buf, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_request_devsave(g: *mut Game, n: i64) -> i32;
    fn ffxu_request_battle(g: *mut Game, field: i64, group: i64, formation: i64) -> i32;
    fn ffxu_set_paused(g: *mut Game, on: i32) -> i32;
    fn ffxu_is_paused(g: *mut Game) -> i32;
    fn ffxu_step(g: *mut Game, updates: u32) -> i32;
    fn ffxu_set_fast(g: *mut Game, on: i32) -> i32;
    fn ffxu_set_focus(g: *mut Game, focused: i32);
    fn ffxu_scan_input(g: *mut Game, scan: i64, down: i32);
    fn ffxu_battle_view(g: *mut Game, out: *mut Buf) -> i32;
    fn ffxu_fast_paths_verify(buf: *mut c_char, cap: u32) -> i32;
}

const CHILD: &str = "FFXU_BATTLE_AB_OUT";
/// Updates recorded once the auto-battle is on (60 s of game time).
const RECORD: u32 = 1800;

fn state(g: *mut Game) -> serde_json::Value {
    let mut bytes = vec![0; 16384];
    let len = unsafe { ffxu_state(g, bytes.as_mut_ptr(), 16384) };
    assert!((0..16384).contains(&len));
    serde_json::from_str(&unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_string_lossy()).unwrap()
}

fn update(g: *mut Game) -> i64 {
    unsafe { ffxu_snapshot_update(g) }
}

fn wait_for(g: *mut Game, seconds: u64, what: &str, mut ready: impl FnMut() -> bool) {
    let deadline = Instant::now() + Duration::from_secs(seconds);
    while !ready() {
        assert_eq!(unsafe { ffxu_is_running(g) }, 1, "{what}: {}", state(g));
        assert!(Instant::now() < deadline, "{what}: {}", state(g));
        sleep(Duration::from_millis(1));
    }
}

/// One update, parked before and after.
fn step(g: *mut Game) {
    let from = update(g);
    assert_eq!(unsafe { ffxu_step(g, 1) }, 1);
    wait_for(g, 20, "step", || unsafe { ffxu_is_paused(g) } == 1 && update(g) > from);
}

/// Steps until `ready` (at most `limit` updates).
fn step_until(g: *mut Game, limit: u32, what: &str, mut ready: impl FnMut() -> bool) {
    for _ in 0..limit {
        if ready() {
            return;
        }
        step(g);
    }
    assert!(ready(), "{what} not after {limit} updates: {}", state(g));
}

/// The fields of one struct from `at`, as (name, type, start, end).
fn fields(s: &StructSchema, b: &[u8], at: &mut usize) -> Vec<(&'static str, Ty, usize, usize)> {
    s.fields
        .iter()
        .map(|f| {
            let start = *at;
            skip(f.ty, b, at);
            (f.name, f.ty, start, *at)
        })
        .collect()
}

fn skip(ty: Ty, b: &[u8], at: &mut usize) {
    let count = |at: &mut usize| {
        let n = usize::from(u16::from_le_bytes([b[*at], b[*at + 1]]));
        *at += 2;
        n
    };
    match ty {
        Ty::U8 | Ty::Bool => *at += 1,
        Ty::U16 | Ty::I16 => *at += 2,
        Ty::U32 | Ty::I32 | Ty::F32 => *at += 4,
        Ty::F64 => *at += 8,
        Ty::Rgb => *at += 3,
        Ty::Vec3 => *at += 12,
        Ty::Mat34 => *at += 48,
        Ty::Mat4 => *at += 64,
        Ty::Str | Ty::Bytes => {
            let n = count(at);
            *at += n;
        }
        Ty::Struct(s) => {
            fields(s(), b, at);
        }
        Ty::List(s) => {
            for _ in 0..count(at) {
                fields(s(), b, at);
            }
        }
    }
}

fn number(ty: Ty, b: &[u8]) -> i64 {
    match ty {
        Ty::U8 | Ty::Bool => i64::from(b[0]),
        Ty::U16 => i64::from(u16::from_le_bytes([b[0], b[1]])),
        Ty::I16 => i64::from(i16::from_le_bytes([b[0], b[1]])),
        Ty::U32 => i64::from(u32::from_le_bytes(b[..4].try_into().unwrap())),
        Ty::I32 => i64::from(i32::from_le_bytes(b[..4].try_into().unwrap())),
        _ => panic!("not a number: {}", ty.name()),
    }
}

/// From the newest snapshot: the game's auto-battle flag and each battler as `name=value` pairs.
fn battlers(g: *mut Game) -> (i64, bool, Vec<String>) {
    let (mut prev, mut curr) = (Buf { ptr: std::ptr::null(), len: 0 }, Buf { ptr: std::ptr::null(), len: 0 });
    let mut meta = [0; 512];
    unsafe { ffxu_snapshots(g, &mut prev, &mut curr, meta.as_mut_ptr(), 512) };
    assert!(!curr.ptr.is_null());
    let b = unsafe { std::slice::from_raw_parts(curr.ptr, curr.len as usize) }.to_vec();
    let root = ffx_state::structs()[0];
    let mut at = 8;
    let top = fields(root, &b, &mut at);
    assert_eq!(at, b.len(), "the snapshot decodes to its end");
    let field = |name: &str| *top.iter().find(|f| f.0 == name).unwrap_or_else(|| panic!("no {name}"));
    let snap_update = number(Ty::U32, &b[field("update").2..]);
    let (_, ty, start, _) = field("boosters");
    let Ty::Struct(boosters) = ty else { panic!("boosters") };
    let mut at = start;
    let auto = fields(boosters(), &b, &mut at)
        .iter()
        .find(|f| f.0 == "auto_battle")
        .is_some_and(|f| b[f.2] != 0);
    let (_, ty, start, _) = field("battlers");
    let Ty::List(battler) = ty else { panic!("battlers") };
    let mut at = start + 2;
    let n = u16::from_le_bytes([b[start], b[start + 1]]);
    let rows = (0..n)
        .map(|_| {
            let mut row = String::new();
            for (name, ty, s, _) in fields(battler(), &b, &mut at) {
                write!(row, "{name}={} ", number(ty, &b[s..])).unwrap();
            }
            row.trim_end().to_owned()
        })
        .collect();
    (snap_update, auto, rows)
}

/// The game's turn order and acting battler (`ffxu_battle_view`), and whether a battle runs.
fn turns(g: *mut Game) -> (bool, String) {
    let mut out = Buf { ptr: std::ptr::null(), len: 0 };
    assert_eq!(unsafe { ffxu_battle_view(g, &mut out) }, 1);
    let b = unsafe { std::slice::from_raw_parts(out.ptr, out.len as usize) }.to_vec();
    assert_eq!(&b[..4], b"FXBV");
    let header = usize::from(u16::from_le_bytes([b[6], b[7]]));
    let (count, n, size) = (usize::from(b[30]), usize::from(b[31]), usize::from(b[40]));
    let at = header + count * size;
    let mut line = format!("acting={} order=", b[22]);
    for k in 0..n {
        let o = at + 4 * k;
        write!(line, "{}:{},", b[o], u16::from_le_bytes([b[o + 2], b[o + 3]])).unwrap();
    }
    (b[12] != 0, line)
}

fn fast_counts() -> String {
    let mut bytes = vec![0; 4096];
    let len = unsafe { ffxu_fast_paths_verify(bytes.as_mut_ptr(), 4096) };
    assert!((0..4096).contains(&len));
    unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_string_lossy().into_owned()
}

/// The child: plays the battle and writes one line per update to `out`.
fn play(out: &Path) {
    let dir = std::env::var("FFX_GAME_DIR").unwrap();
    let docs = out.with_extension("documents");
    let ini = docs.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster");
    std::fs::create_dir_all(&ini).unwrap();
    std::fs::write(docs.join(".ffxu-sandbox"), "FFX Unity private documents v1\n").unwrap();
    std::fs::write(ini.join("GameSetting.ini"), "Language=en\r\n").unwrap();
    let dir_c = CString::new(dir).unwrap();
    let docs_c = CString::new(docs.to_str().unwrap()).unwrap();
    let mut error = [0; 512];
    let g = unsafe { ffxu_start(dir_c.as_ptr(), docs_c.as_ptr(), error.as_mut_ptr(), 512) };
    assert!(!g.is_null(), "{}", unsafe { CStr::from_ptr(error.as_ptr()) }.to_string_lossy());
    unsafe { ffxu_set_focus(g, 1) };
    wait_for(g, 120, "boot", || {
        state(g)["event_frame"].as_u64().is_some_and(|n| n > 5) && update(g) > 30
    });
    assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
    wait_for(g, 20, "park", || unsafe { ffxu_is_paused(g) } == 1);
    assert_eq!(unsafe { ffxu_set_fast(g, 1) }, 1);

    // Lane B468: the answer comes before the move. The save block names Besaid in the update that
    // answers; the event frame is reset in that same update, whose end advances `updates` (see
    // `landed` in the library's tests). The game is parked here, so no update runs between the
    // read and the request: the read's update plus one is still at least the answering update.
    let asked = state(g)["updates"].as_u64().unwrap();
    assert_eq!(unsafe { ffxu_request_devsave(g, 7) }, 1);
    step_until(g, 4000, "devsave 7", || {
        let s = state(g);
        s["map"] == 0x46
            && s["updates"].as_u64().is_some_and(|n| n > asked + 1)
            && s["event_frame"].as_u64().is_some_and(|n| n > 45)
    });
    for _ in 0..30 {
        step(g);
    }
    assert_eq!(unsafe { ffxu_request_battle(g, 6, 0, 0) }, 1);
    step_until(g, 3000, "battle 6", || turns(g).0 && !battlers(g).2.is_empty());
    // the game's auto-battle (F4), as a player turns it on
    for _ in 0..3 {
        if battlers(g).1 {
            break;
        }
        unsafe { ffxu_scan_input(g, 0x3e, 1) };
        (0..3).for_each(|_| step(g));
        unsafe { ffxu_scan_input(g, 0x3e, 0) };
        (0..3).for_each(|_| step(g));
    }
    assert!(battlers(g).1, "auto-battle never came on");

    let mut text = String::new();
    let start = update(g);
    for _ in 0..RECORD {
        step(g);
        let (u, auto, rows) = battlers(g);
        let (in_battle, order) = turns(g);
        writeln!(text, "{} battle={} auto={} {order} | {}", u - start, u8::from(in_battle), u8::from(auto), rows.join(" | ")).unwrap();
    }
    writeln!(text, "# {}", fast_counts().replace('\n', " / ")).unwrap();
    std::fs::write(out, text).unwrap();
    assert_eq!(unsafe { ffxu_set_paused(g, 0) }, 1);
    assert_eq!(unsafe { ffxu_stop(g, 10.0) }, 1);
}

/// The battle's events in order, with no timing: one entry each time who acts, the turn order's actors
/// or the battlers' HP, MP, KO or damage change. CTB counts and update numbers are left out: the
/// control run shows the game itself drifts by an update or two at the battle's start (the battle's
/// load), so two runs agree on what happens and in which order, not on the update it happens at.
fn events(record: &str) -> Vec<String> {
    let mut out: Vec<String> = Vec::new();
    for line in record.lines().filter(|l| !l.starts_with('#')) {
        let mut parts = line.split(" | ");
        let head = parts.next().unwrap_or_default();
        let acting = head.split(' ').find(|w| w.starts_with("acting=")).unwrap_or("acting=?");
        let actors: Vec<&str> = head
            .split(' ')
            .find_map(|w| w.strip_prefix("order="))
            .unwrap_or_default()
            .split(',')
            .filter(|t| !t.is_empty())
            .map(|t| t.split(':').next().unwrap_or_default())
            .collect();
        let rows: Vec<String> =
            parts.map(|r| r.split(' ').filter(|w| !w.starts_with("ctb=")).collect::<Vec<_>>().join(" ")).collect();
        let event = format!("{acting} order={} | {}", actors.join(","), rows.join(" | "));
        if out.last() != Some(&event) {
            out.push(event);
        }
    }
    out
}

/// The entries of `events` whose battler rows differ from the entry before: the hits.
fn hits(events: &[String]) -> usize {
    let rows = |e: &String| e.split_once(" | ").map(|x| x.1.to_owned()).unwrap_or_default();
    events.windows(2).filter(|w| rows(&w[0]) != rows(&w[1])).count()
}

/// The first index where two event lists differ over their common length, if any.
fn first_diff(a: &[String], b: &[String]) -> Option<usize> {
    a.iter().zip(b).position(|(x, y)| x != y)
}

#[test]
fn a_battle_plays_the_same_with_the_fast_paths_off() {
    if let Ok(out) = std::env::var(CHILD) {
        play(Path::new(&out));
        return;
    }
    let Some(_) = ffx_import::test_support::game_dir(
        "fast_paths_battle_ab::a_battle_plays_the_same_with_the_fast_paths_off",
    ) else {
        return;
    };
    assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    let root = Path::new(env!("CARGO_MANIFEST_DIR")).parent().unwrap().parent().unwrap();
    let scratch = root.join(".scratch/native").join(format!("battle-ab-{}", std::process::id()));
    std::fs::create_dir_all(&scratch).unwrap();
    let run = |label: &str, fast: &str| -> String {
        let out: PathBuf = scratch.join(format!("{label}.txt"));
        let status = Command::new(std::env::current_exe().unwrap())
            .args(["--exact", "a_battle_plays_the_same_with_the_fast_paths_off", "--nocapture", "--test-threads=1"])
            .env(CHILD, &out)
            .env("FFXU_FAST_SKELETON_BOUNDS", fast)
            .env("FFXU_FAST_CALC_ELEMENT", fast)
            // game time steps by the updates alone, so the host's load cannot change what the battle does
            // (FFXU_BATTLE_AB_REAL_CLOCK=1 gives the old real-clock runs back, to see the load's effect)
            .env("FFXU_VIRTUAL_CLOCK", if std::env::var_os("FFXU_BATTLE_AB_REAL_CLOCK").is_some() { "0" } else { "1" })
            .env_remove("FFXU_FAST_VERIFY")
            .status()
            .unwrap();
        assert!(status.success(), "{label} run: {status}");
        std::fs::read_to_string(out).unwrap()
    };
    let on = run("on", "1");
    let control = run("on-again", "1");
    let off = run("off", "0");
    let tail = |r: &str| r.lines().last().unwrap_or_default().to_owned();
    eprintln!("on: {}\non again: {}\noff: {}", tail(&on), tail(&control), tail(&off));
    // the fast paths took the calls with them on, and none with them off
    assert!(!tail(&on).contains("fast 0 ") && tail(&off).matches("fast 0 ").count() == 2, "{}", tail(&off));
    let (e_on, e_control, e_off) = (events(&on), events(&control), events(&off));
    let common = e_on.len().min(e_control.len()).min(e_off.len());
    eprintln!(
        "events: on {} control {} off {} (common {common}); hits in common: {}",
        e_on.len(),
        e_control.len(),
        e_off.len(),
        hits(&e_on[..common])
    );
    for e in &e_on[..common] {
        eprintln!("  {e}");
    }
    eprintln!(
        "first difference: on vs control {:?}, on vs off {:?}, control vs off {:?}",
        first_diff(&e_on, &e_control),
        first_diff(&e_on, &e_off),
        first_diff(&e_control, &e_off)
    );
    // the events where two runs part, to read what differs
    for (name, a, b) in [("on/control", &e_on, &e_control), ("on/off", &e_on, &e_off), ("control/off", &e_control, &e_off)] {
        if let Some(i) = first_diff(a, b) {
            eprintln!("{name} part at event {i}:\n  first:  {}\n  second: {}", a[i], b[i]);
        }
    }
    // enough of the battle in every run to mean something: several hits and turns
    assert!(common >= 12 && hits(&e_on[..common]) >= 3, "too little battle: {e_on:#?}");
    // the game repeats itself (the control), and the off run plays the same events in the same order
    assert_eq!(first_diff(&e_on, &e_control), None, "the control run differs: the battle is not repeatable here");
    assert_eq!(first_diff(&e_on, &e_off), None, "the battle differs with the fast paths off");
    assert_eq!(first_diff(&e_control, &e_off), None, "the battle differs with the fast paths off (control)");
    let _ = std::fs::remove_dir_all(&scratch);
}
