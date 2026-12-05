// SPDX-License-Identifier: MIT OR Apache-2.0

//! The battle cameras' ABI against the game (lane B52): a Besaid battle's idle cameras are read from the
//! formation's own script, the game's own shot is named from the live camera, and it is named again after a
//! command's own cameras. Skipped without `FFX_GAME_DIR`. Its own test binary: the host boots once per process.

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
        sleep(Duration::from_millis(15));
    }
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
    request: u32,
    eye: [f32; 3],
    look_at: [f32; 3],
    name: String,
    /// The shot the live camera stands at (None: another camera, or not known yet).
    showing: Option<usize>,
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
    // reserved until a pick is made: auto, and all zero
    assert_eq!((b[10], b[11], b[13], b[77]), (0xff, 0, 0, 0));
    assert!(b[16..28].iter().all(|&v| v == 0));
    Cameras {
        age: u32_at(72),
        serial: u32_at(68),
        in_battle: b[6] != 0,
        why: b[7],
        game_shot: usize::from(b[9]),
        request: u32_at(28),
        eye: [f(32), f(36), f(40)],
        look_at: [f(44), f(48), f(52)],
        name: b[56..68]
            .iter()
            .take_while(|&&c| c != 0)
            .map(|&c| char::from(c))
            .collect(),
        showing: (b[76] != 0xff).then(|| usize::from(b[76])),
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

#[test]
fn a_battles_cameras_are_read_and_the_game_own_shot_is_named() {
    let Ok(dir) = std::env::var("FFX_GAME_DIR") else {
        eprintln!("skipping the battle cameras test (FFX_GAME_DIR is unset)");
        return;
    };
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
    assert_eq!(unsafe { ffxu_request_devsave(g, 7) }, 1);
    wait_for(g, 60, "the developer save", || {
        state()["map"] == 0x46 && state()["event_frame"].as_u64().is_some_and(|n| n > 45)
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
            "age {} why {} {}: {} shots, the game's own {}, showing {:?}, moving {}, slot {:#x}, eye {:?}",
            c.age, c.why, c.name, c.shots.len(), c.game_shot, c.showing, c.moving, c.request, c.eye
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
    // the party stands: the game's own shot is the default, and it is where the camera is
    assert_eq!(first.game_shot, first.shots.len() - 1);
    assert_eq!(first.showing, Some(first.shots.len() - 1), "the game's own shot is showing");
    assert_eq!(first.shots.last().unwrap().place, Some(first.eye));
    let own = first.eye;
    let own_shot = first.shots.len() - 1;
    // the camera stays there while the game waits for a command
    sleep(Duration::from_millis(500));
    let idle = cameras(g);
    assert_eq!(idle.showing, Some(own_shot));
    assert!(near(idle.eye, own), "{idle:?}");
    // a command plays with its own cameras: none of the list shows, and the game's own shot is back after
    unsafe { ffxu_set_focus(g, 1) };
    let mut ran = false;
    for _ in 0..30 {
        tap(g, 0x1c);
        let until = Instant::now() + Duration::from_millis(600);
        while Instant::now() < until {
            if cameras(g).showing.is_none() {
                ran = true;
                break;
            }
            sleep(Duration::from_millis(15));
        }
        if ran {
            break;
        }
    }
    assert!(ran, "the command never ran: its camera never took over");
    wait_for(g, 30, "the game's own shot back after the command", || cameras(g).showing == Some(own_shot));
    sleep(Duration::from_millis(200));
    let back = cameras(g);
    assert!(near(back.eye, own), "the game's own shot again: {back:?}");
    assert_eq!(unsafe { ffxu_battle_cameras(g, std::ptr::null_mut(), 464) }, 0);
    assert_eq!(unsafe { ffxu_battle_cameras(g, [0u8; 8].as_mut_ptr(), 8) }, 0);
    assert_eq!(unsafe { ffxu_stop(g, 10.0) }, 1);
    std::mem::forget(guard);
    std::fs::remove_dir_all(scratch).unwrap();
}
