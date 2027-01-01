// SPDX-License-Identifier: MIT OR Apache-2.0

//! The battle cameras' ABI against the game (lane B52): a Besaid battle's idle cameras are read from the
//! formation's own script, each pick moves the game's camera, a command's own cameras play and the pick comes
//! back, auto restores the game's shot, and a reader that stops looking gets it restored too. Skipped without
//! `FFX_GAME_DIR`. Its own test binary: the host boots once per process.

use std::ffi::{CStr, CString, c_char};
use std::path::Path;
use std::thread::sleep;
use std::time::{Duration, Instant};

#[repr(C)]
struct Game {
    _private: [u8; 0],
}

// ffx_unity_core's exports (native/include/ffx_unity.h).
#[allow(unused_extern_crates)]
extern crate ffx_unity_core;
unsafe extern "C" {
    fn ffxu_start(
        dir: *const c_char,
        documents: *const c_char,
        error: *mut c_char,
        cap: u32,
    ) -> *mut Game;
    fn ffxu_stop(g: *mut Game, timeout: f64) -> i32;
    fn ffxu_is_running(g: *mut Game) -> i32;
    fn ffxu_state(g: *mut Game, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_snapshot_update(g: *mut Game) -> i64;
    fn ffxu_request_devsave(g: *mut Game, n: i64) -> i32;
    fn ffxu_request_battle(g: *mut Game, field: i64, group: i64, formation: i64) -> i32;
    fn ffxu_set_focus(g: *mut Game, focused: i32);
    fn ffxu_scan_input(g: *mut Game, scan: i64, down: i32);
    fn ffxu_battle_cameras(g: *mut Game, out: *mut u8, cap: u32) -> i32;
    fn ffxu_battle_camera_pick(g: *mut Game, shot: i32) -> i32;
}

fn text(g: *mut Game, f: unsafe extern "C" fn(*mut Game, *mut c_char, u32) -> i32) -> String {
    let mut bytes = vec![0; 8192];
    let len = unsafe { f(g, bytes.as_mut_ptr(), 8192) };
    assert!((0..8192).contains(&len));
    unsafe { CStr::from_ptr(bytes.as_ptr()) }
        .to_string_lossy()
        .into_owned()
}

fn wait_for(g: *mut Game, seconds: u64, what: &str, mut ready: impl FnMut() -> bool) {
    let deadline = Instant::now() + Duration::from_secs(seconds);
    while !ready() {
        assert_eq!(unsafe { ffxu_is_running(g) }, 1, "{what}: {}", text(g, ffxu_state));
        assert!(Instant::now() < deadline, "{what}: {}", text(g, ffxu_state));
        sleep(Duration::from_millis(4));
    }
}

/// Lets the game run `updates` updates.
fn run(g: *mut Game, updates: i64) {
    let from = unsafe { ffxu_snapshot_update(g) };
    wait_for(g, 30, "updates", || unsafe { ffxu_snapshot_update(g) } >= from + updates);
}

#[derive(Debug, Clone, Default)]
struct Shot {
    id: Option<i16>,
    ids: u8,
    label: u32,
    /// Where the camera stood while this shot showed (once seen).
    place: Option<[f32; 3]>,
}

#[derive(Debug, Clone, Default)]
struct Cameras {
    in_battle: bool,
    /// Why no shots: 0 shots, 1 no idle entry, 2 malformed, 3 no site, 4 one shot, 5 no battle.
    why: u8,
    /// Boundaries seen in this battle, and which battle it is.
    age: u32,
    serial: u32,
    game_shot: usize,
    pick: Option<usize>,
    written: bool,
    pending: bool,
    writes: u32,
    restores: u32,
    requests: u32,
    request: u32,
    eye: [f32; 3],
    look_at: [f32; 3],
    name: String,
    /// The shot the live camera stands at (None: another camera, or not known yet).
    showing: Option<usize>,
    refused: u8,
    moving: bool,
    shots: Vec<Shot>,
}

impl Cameras {
    /// The list was read and the game's idle camera is showing.
    fn ready(&self) -> bool {
        self.in_battle && self.why == 0 && self.shots.len() >= 2 && self.showing.is_some()
    }
}

fn cameras(g: *mut Game) -> Cameras {
    let mut out = [0u8; 464];
    let len = unsafe { ffxu_battle_cameras(g, out.as_mut_ptr(), 464) };
    assert!(len > 0, "no state: {}", text(g, ffxu_state));
    let b = &out[..len as usize];
    assert_eq!(&b[..4], b"FXBC");
    let u16_at = |o: usize| u16::from_le_bytes([b[o], b[o + 1]]);
    let u32_at = |o: usize| u32::from_le_bytes(b[o..o + 4].try_into().unwrap());
    let f = |o: usize| f32::from_le_bytes(b[o..o + 4].try_into().unwrap());
    assert_eq!(u16_at(4), 1);
    let count = usize::from(b[8]);
    assert_eq!(b.len(), 80 + 24 * count);
    Cameras {
        age: u32_at(72),
        serial: u32_at(68),
        in_battle: b[6] != 0,
        why: b[7],
        game_shot: usize::from(b[9]),
        pick: (b[10] != 0xff).then(|| usize::from(b[10])),
        written: b[11] != 0,
        pending: b[13] != 0,
        writes: u32_at(16),
        restores: u32_at(20),
        requests: u32_at(24),
        request: u32_at(28),
        eye: [f(32), f(36), f(40)],
        look_at: [f(44), f(48), f(52)],
        name: b[56..68]
            .iter()
            .take_while(|&&c| c != 0)
            .map(|&c| char::from(c))
            .collect(),
        showing: (b[76] != 0xff).then(|| usize::from(b[76])),
        refused: b[77],
        moving: b[78] != 0,
        shots: (0..count)
            .map(|k| {
                let o = 80 + 24 * k;
                let id = i16::from_le_bytes([b[o], b[o + 1]]);
                Shot {
                    id: (id != i16::MIN).then_some(id),
                    ids: b[o + 2],
                    label: u32_at(o + 4),
                    place: (b[o + 3] != 0).then(|| [f(o + 8), f(o + 12), f(o + 16)]),
                }
            })
            .collect(),
    }
}

fn tap(g: *mut Game, scan: i64) {
    let update = || unsafe { ffxu_snapshot_update(g) };
    let from = update();
    unsafe { ffxu_scan_input(g, scan, 1) };
    wait_for(g, 5, "key held", || update() >= from + 3);
    unsafe { ffxu_scan_input(g, scan, 0) };
    wait_for(g, 5, "key released", || update() >= from + 6);
}

fn near(a: [f32; 3], b: [f32; 3]) -> bool {
    (0..3).all(|k| (a[k] - b[k]).abs() < 0.01)
}

/// Waits until the pick `shot` is written and the live camera stands at shot `at`'s place, and returns the eye.
fn shown(g: *mut Game, shot: Option<usize>, at: usize, what: &str) -> [f32; 3] {
    wait_for(g, 10, what, || {
        let c = cameras(g);
        c.pick == shot && c.written == shot.is_some() && !c.pending && c.showing == Some(at)
    });
    // the cut settles within a few frames: the eye then stays put
    run(g, 12);
    let last = cameras(g).eye;
    assert_eq!(cameras(g).showing, Some(at), "the camera moved on from shot {at}");
    last
}

#[test]
fn a_battles_cameras_are_read_picked_held_and_given_back() {
    let Some(dir) = ffx_import::test_support::game_dir(
        "battle_cameras::a_battles_cameras_are_read_picked_held_and_given_back",
    ) else {
        return;
    };
    let dir = dir.to_str().unwrap().to_owned();
    assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    let root = Path::new(env!("CARGO_MANIFEST_DIR"))
        .parent()
        .unwrap()
        .parent()
        .unwrap();
    let scratch = root
        .join(".scratch/native")
        .join(format!("battle-cameras-{}", std::process::id()));
    let docs = scratch.join("documents");
    std::fs::create_dir_all(&docs).unwrap();
    // English, as the player's `--language=en` sets it before the boot: the
    // core takes a folder that carries its sandbox marker
    let ini = docs.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster");
    std::fs::create_dir_all(&ini).unwrap();
    std::fs::write(docs.join(".ffxu-sandbox"), "FFX Unity private documents v1\n").unwrap();
    std::fs::write(ini.join("GameSetting.ini"), "Language=en\r\n").unwrap();
    let dir_c = CString::new(dir).unwrap();
    let docs_c = CString::new(docs.to_str().unwrap()).unwrap();
    let mut error = [0; 512];
    // game time goes by the updates alone, as fast as the machine makes them. SAFETY: set before the host starts any
    // thread; this test binary has one test.
    unsafe { std::env::set_var("FFXU_VIRTUAL_CLOCK", "1") };
    let _slot = ffx_import::test_support::game_slot();
    let g = unsafe { ffxu_start(dir_c.as_ptr(), docs_c.as_ptr(), error.as_mut_ptr(), 512) };
    assert!(
        !g.is_null(),
        "{}",
        unsafe { CStr::from_ptr(error.as_ptr()) }.to_string_lossy()
    );
    struct StopOnUnwind(*mut Game);
    impl Drop for StopOnUnwind {
        fn drop(&mut self) {
            unsafe {
                ffxu_stop(self.0, 10.0);
            }
        }
    }
    let guard = StopOnUnwind(g);
    let state = || -> serde_json::Value { serde_json::from_str(&text(g, ffxu_state)).unwrap() };
    wait_for(g, 60, "boot", || {
        state()["event_frame"].as_u64().is_some_and(|n| n > 5)
            && unsafe { ffxu_snapshot_update(g) } > 30
    });
    let outside = cameras(g);
    assert!(!outside.in_battle && outside.why == 5 && outside.shots.is_empty());
    assert_eq!((outside.writes, outside.restores, outside.requests), (0, 0, 0));
    // Lane B468: the answer comes before the move. The save block names Besaid in the update
    // that answers; the event frame is reset in that same update, whose end advances `updates`.
    // So map and frame alone can pass inside it (see `landed` in the library's tests). `updates`
    // is read after the request, plus one: read before it, a slow test thread lets the ask slip
    // past updates, and the window opens again.
    assert_eq!(unsafe { ffxu_request_devsave(g, 7) }, 1);
    let asked = state()["updates"].as_u64().unwrap();
    wait_for(g, 60, "the developer save", || {
        let s = state();
        s["map"] == 0x46
            && s["updates"].as_u64().is_some_and(|n| n > asked + 1)
            && s["event_frame"].as_u64().is_some_and(|n| n > 45)
    });
    // Besaid's beach with the party: battle 6 (the formation file `bsil07_00`)
    assert_eq!(unsafe { ffxu_request_battle(g, 6, 0, 0) }, 1);
    // the battle's first seconds: the camera every half second (for a run that never gets there)
    let mut tick = 0u32;
    let mut last = String::new();
    wait_for(g, 90, "the battle's cameras", || {
        tick += 1;
        let c = cameras(g);
        let line = format!(
            "age {} why {} {}: {} shots, the game's own {}, showing {:?}, moving {}, pick {:?}, written {}, pending {}, slot {:#x}, eye {:?}",
            c.age, c.why, c.name, c.shots.len(), c.game_shot, c.showing, c.moving, c.pick,
            u8::from(c.written), u8::from(c.pending), c.request, c.eye
        );
        if line != last && (tick.is_multiple_of(30) || c.showing.is_some()) {
            eprintln!("cameras: {line}");
            last = line;
        }
        c.ready()
    });
    let first = cameras(g);
    eprintln!(
        "{}: {} shots, the game's own {}, eye {:?} look-at {:?}",
        first.name,
        first.shots.len(),
        first.game_shot,
        first.eye,
        first.look_at
    );
    for (k, s) in first.shots.iter().enumerate() {
        eprintln!(
            "  shot {k}: id {:?} ({} case ids reach it), label {:#x}, place {:?}",
            s.id, s.ids, s.label, s.place
        );
    }
    assert_eq!(first.name, "bsil07_00");
    assert!(first.serial >= 2, "the field's scene, then the battle: {}", first.serial);
    assert_eq!(first.shots.len(), 9, "the party's default and the aeons' shots");
    assert_eq!(first.shots.last().unwrap().id, None, "the default comes last");
    assert_eq!((first.pick, first.written, first.writes), (None, false, 0), "a battle starts in auto");
    // the party stands: the game's own shot is the default, and it is where the camera is
    assert_eq!(first.game_shot, first.shots.len() - 1);
    assert_eq!(first.showing, Some(first.shots.len() - 1), "the game's own shot is showing");
    assert_eq!(first.shots.last().unwrap().place, Some(first.eye));
    let own = first.eye;
    // every shot's eye, by shot (the game's own last), each somewhere else than the others; the pick holds
    let mut places = vec![[0.0; 3]; first.shots.len()];
    *places.last_mut().unwrap() = own;
    for k in 0..first.shots.len() - 1 {
        assert_eq!(unsafe { ffxu_battle_camera_pick(g, k as i32) }, 1);
        let eye = shown(g, Some(k), k, &format!("shot {k} shown"));
        eprintln!("  pick {k}: eye {eye:?}");
        assert!(
            places.iter().all(|p| !near(*p, eye)),
            "shot {k} stands where another does: {eye:?}"
        );
        places[k] = eye;
    }
    let learned = cameras(g);
    for k in 0..first.shots.len() {
        eprintln!("  shot {k}: place {:?}", learned.shots[k].place);
        assert_eq!(learned.shots[k].place, Some(places[k]), "shot {k}'s place was learned");
    }
    let held = first.shots.len() - 2;
    let held_eye = shown(g, Some(held), held, "the held shot");
    // a command plays with its own cameras, and the pick comes back when it has ended
    unsafe { ffxu_set_focus(g, 1) };
    let mut ran = false;
    for _ in 0..30 {
        tap(g, 0x1c);
        let until = unsafe { ffxu_snapshot_update(g) } + 18;
        while unsafe { ffxu_snapshot_update(g) } < until {
            if cameras(g).showing.is_none() {
                ran = true;
                break;
            }
            sleep(Duration::from_millis(4));
        }
        if ran {
            break;
        }
    }
    assert!(ran, "the command never ran: its camera never took over");
    wait_for(g, 30, "the pick back after the command", || cameras(g).showing == Some(held));
    run(g, 6);
    let back = cameras(g);
    assert_eq!((back.pick, back.written, back.restores), (Some(held), true, 0), "the pick held all along");
    assert!(near(back.eye, held_eye), "{back:?}");
    // auto: the game's bytes are back, and its own shot with them
    assert_eq!(unsafe { ffxu_battle_camera_pick(g, -1) }, 1);
    let own_shot = first.shots.len() - 1;
    let eye = shown(g, None, own_shot, "auto shown");
    assert!(near(eye, own), "auto shows the game's own shot again: {eye:?} vs {own:?}");
    let auto = cameras(g);
    assert_eq!((auto.written, auto.restores, auto.refused), (false, 1, 0));
    // one idle request a pick, and one for auto
    assert!(auto.requests >= u32::try_from(first.shots.len()).unwrap(), "{}", auto.requests);
    // outside a pick the game runs as before: nothing more is written
    run(g, 15);
    let idle = cameras(g);
    assert_eq!((idle.writes, idle.restores), (auto.writes, auto.restores));
    assert!(near(idle.eye, own));
    // a reader that stops looking loses its pick: the module gives the camera back on its own, then sleeps.
    // (the first read after the pause starts the battle afresh: no counters, the list read again)
    assert_eq!(unsafe { ffxu_battle_camera_pick(g, held as i32) }, 1);
    let _ = shown(g, Some(held), held, "the held shot again");
    run(g, 135); // (it sleeps after 120)
    wait_for(g, 15, "the game's own shot after the reader left", || {
        let c = cameras(g);
        c.showing == Some(own_shot) && near(c.eye, own)
    });
    let fresh = cameras(g);
    assert_eq!((fresh.pick, fresh.written, fresh.writes, fresh.restores), (None, false, 0, 0), "a fresh battle");
    assert_eq!(unsafe { ffxu_battle_camera_pick(g, 99) }, 1, "an ask past the list is dropped");
    run(g, 6);
    let dropped = cameras(g);
    assert_eq!((dropped.pick, dropped.written, dropped.writes), (None, false, fresh.writes));
    assert_eq!(unsafe { ffxu_battle_cameras(g, std::ptr::null_mut(), 464) }, 0);
    assert_eq!(unsafe { ffxu_battle_cameras(g, [0u8; 8].as_mut_ptr(), 8) }, 0);
    assert_eq!(unsafe { ffxu_stop(g, 10.0) }, 1);
    std::mem::forget(guard);
    std::fs::remove_dir_all(scratch).unwrap();
}
