// SPDX-License-Identifier: MIT OR Apache-2.0

//! The battle UI's ABI against the game (lane B10): a battle from the
//! Besaid developer save, its battlers' names decoded, the turn order and
//! the command preview. Skipped without `FFX_GAME_DIR`. Its own test binary:
//! the host boots once per process.

use std::ffi::{CStr, CString, c_char};
use std::path::Path;
use std::thread::sleep;
use std::time::{Duration, Instant};

#[repr(C)]
struct Game {
    _private: [u8; 0],
}

#[repr(C)]
struct Buf {
    ptr: *const u8,
    len: u32,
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
    fn ffxu_request_results(g: *mut Game, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_set_focus(g: *mut Game, focused: i32);
    fn ffxu_scan_input(g: *mut Game, scan: i64, down: i32);
    fn ffxu_classic_open(g: *mut Game, dir: *const c_char, cache: *const c_char) -> i32;
    fn ffxu_decode_text(
        g: *mut Game,
        text: *const u8,
        len: u32,
        language: *const c_char,
        buf: *mut c_char,
        cap: u32,
    ) -> i32;
    fn ffxu_battle_view(g: *mut Game, out: *mut Buf) -> i32;
    fn ffxu_battler_name(g: *mut Game, index: i32, buf: *mut c_char, cap: u32) -> i32;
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

#[derive(Debug, Clone)]
struct Battler {
    index: u8,
    flags: u8,
    icon: (u8, u8),
    slot: i16,
    tick: u8,
    name: Vec<u8>,
    /// Lane B28: the model's head point and the feet's height (y down), when set.
    head: Option<([f32; 3], f32)>,
}

#[derive(Debug, Clone)]
struct View {
    in_battle: bool,
    preview: Option<(u8, u8, u32, u16)>,
    acting: u8,
    battlers: Vec<Battler>,
    turns: Vec<(u8, u16)>,
    preview_turns: Vec<(u8, u16)>,
    growth: Vec<(i32, u32, u8)>,
}

fn view(g: *mut Game) -> View {
    let mut out = Buf {
        ptr: std::ptr::null(),
        len: 0,
    };
    assert_eq!(unsafe { ffxu_battle_view(g, &mut out) }, 1);
    let b = unsafe { std::slice::from_raw_parts(out.ptr, out.len as usize) }.to_vec();
    assert_eq!(&b[..4], b"FXBV");
    let u16_at = |o: usize| u16::from_le_bytes([b[o], b[o + 1]]);
    let u32_at = |o: usize| u32::from_le_bytes(b[o..o + 4].try_into().unwrap());
    assert_eq!(u16_at(4), 6);
    let header = usize::from(u16_at(6));
    let (count, turns, size, chars) = (
        usize::from(b[30]),
        usize::from(b[31]),
        usize::from(b[40]),
        usize::from(b[41]),
    );
    // no gear rows outside the results screen's exchange
    assert_eq!((u16_at(34), b[43], b[48]), (0, 8, 16));
    // the open command list's cells (lane B21), comparison (B80), target masks (B92), and reserve members (B85)
    let cells = usize::from(u16_at(64)) * usize::from(b[66]);
    let compare = if b[68] != 0 { usize::from(b[69]) } else { 0 };
    let target_bytes = 4 * (usize::from(b[72]) + usize::from(b[73]));
    let mut reserve_at =
        header + count * size + 8 * turns + 12 * chars + 4 * 16 + cells + compare + target_bytes;
    for _ in 0..usize::from(b[71]) {
        assert!(reserve_at + 24 <= b.len());
        let statuses = usize::from(b[reserve_at + 6]);
        reserve_at += 24;
        for _ in 0..statuses {
            assert!(reserve_at < b.len());
            let n = usize::from(b[reserve_at]);
            reserve_at += 1 + n;
        }
    }
    assert_eq!(b.len(), reserve_at);
    let battlers = (0..count)
        .map(|i| {
            let r = &b[header + i * size..][..size];
            Battler {
                index: r[0],
                flags: r[1],
                icon: (r[2], r[3]),
                slot: i16::from_le_bytes([r[6], r[7]]),
                tick: r[10],
                name: r[12..12 + usize::from(r[9])].to_vec(),
                head: (size >= 72 && r[55] == 1).then(|| {
                    let f = |o: usize| f32::from_le_bytes(r[o..o + 4].try_into().unwrap());
                    ([f(56), f(60), f(64)], f(68))
                }),
            }
        })
        .collect();
    let list = |from: usize| -> Vec<(u8, u16)> {
        (0..turns)
            .map(|k| (b[from + 4 * k], u16_at(from + 4 * k + 2)))
            .collect()
    };
    let at = header + count * size;
    let g_at = at + 8 * turns;
    View {
        in_battle: b[12] != 0,
        preview: (b[13] != 0).then(|| (b[14], b[15], u32_at(16), u16_at(20))),
        acting: b[22],
        battlers,
        turns: list(at),
        preview_turns: list(at + 4 * turns),
        growth: (0..chars)
            .map(|c| {
                let o = g_at + 12 * c;
                (u32_at(o).cast_signed(), u32_at(o + 4), b[o + 8])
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

#[test]
fn a_battles_names_order_and_preview() {
    let Some(dir) =
        ffx_import::test_support::game_dir("battle_view::a_battles_names_order_and_preview")
    else {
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
        .join(format!("battle-view-{}", std::process::id()));
    let docs = scratch.join("documents");
    let cache = scratch.join("classic");
    std::fs::create_dir_all(&cache).unwrap();
    // English, as the player's `--language=en` sets it before the boot: the
    // core takes a folder that carries its sandbox marker
    let ini = docs.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster");
    std::fs::create_dir_all(&ini).unwrap();
    std::fs::write(docs.join(".ffxu-sandbox"), "FFX Unity private documents v1\n").unwrap();
    std::fs::write(ini.join("GameSetting.ini"), "Language=en\r\n").unwrap();
    let dir_c = CString::new(dir).unwrap();
    let docs_c = CString::new(docs.to_str().unwrap()).unwrap();
    let cache_c = CString::new(cache.to_str().unwrap()).unwrap();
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
    assert!(!view(g).in_battle);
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
    let _ = text(g, ffxu_request_results);
    let before = view(g);
    assert!(!before.in_battle && before.battlers.is_empty());
    assert_eq!(before.growth.len(), 18);
    assert!(before.growth[0].0 > 0, "Tidus's next level takes AP");
    assert_eq!(unsafe { ffxu_request_battle(g, 3, 0, 0) }, 1);
    wait_for(g, 90, "the battle", || {
        let v = view(g);
        v.in_battle
            && v.battlers.iter().any(|b| b.index >= 20 && !b.name.is_empty() && b.slot >= 0)
            && v.turns[0].0 != 0xff
    });
    assert_eq!(unsafe { ffxu_classic_open(g, dir_c.as_ptr(), cache_c.as_ptr()) }, 1);
    let en = CString::new("en").unwrap();
    let decode = |bytes: &[u8]| -> String {
        let mut out = [0; 256];
        let n = unsafe {
            ffxu_decode_text(
                g,
                bytes.as_ptr(),
                bytes.len() as u32,
                en.as_ptr(),
                out.as_mut_ptr(),
                256,
            )
        };
        assert!((0..256).contains(&n));
        unsafe { CStr::from_ptr(out.as_ptr()) }
            .to_string_lossy()
            .into_owned()
    };
    let v = view(g);
    for b in &v.battlers {
        let mut raw = [0; 64];
        let n = unsafe { ffxu_battler_name(g, i32::from(b.index), raw.as_mut_ptr(), 64) };
        assert_eq!(n as usize, b.name.len());
        let name = decode(&b.name);
        eprintln!(
            "battler {:2}: {name:12} flags {:02x} icon {:02x}/{} slot {:3} tick {}",
            b.index, b.flags, b.icon.0, b.icon.1, b.slot, b.tick
        );
        if b.flags & 0x10 != 0 {
            assert!(
                name.chars().count() >= 2 && name.chars().all(char::is_alphanumeric),
                "{name:?}"
            );
        }
    }
    assert_eq!(unsafe { ffxu_battler_name(g, 30, std::ptr::null_mut(), 0) }, 0);
    // lane B28: every shown fiend standing on the field (a slot: its field character, so a model) has its
    // model's head point, above its feet (y down); one still coming on (slot -1) has no model yet
    for b in v.battlers.iter().filter(|b| b.index >= 20 && b.flags & 0x10 != 0 && b.slot >= 0) {
        let (head, feet) = b.head.unwrap_or_else(|| panic!("fiend {} has no head point", b.index));
        eprintln!("battler {:2}: head {head:?} feet {feet}", b.index);
        assert!(feet > head[1], "the head is above the feet: {head:?} {feet}");
    }
    // the order: only battlers in it, ticks never falling
    let order: Vec<_> = v.turns.iter().take_while(|t| t.0 != 0xff).collect();
    eprintln!("turns: {:?}", &v.turns[..12]);
    assert!(order.len() >= 8);
    assert!(order.windows(2).all(|w| w[0].1 <= w[1].1), "{order:?}");
    for t in &order {
        let b = v.battlers.iter().find(|b| b.index == t.0).expect("a battler");
        assert_eq!(b.flags & 3, 1, "{b:?}");
    }
    // the command window: the game previews the hovered command
    unsafe { ffxu_set_focus(g, 1) };
    let mut seen = None;
    wait_for(g, 60, "the command preview", || {
        let v = view(g);
        seen = v.preview.map(|p| (p, v.clone()));
        seen.is_some()
    });
    let ((actor, rank, targets, command), with) = seen.unwrap();
    eprintln!(
        "preview: actor {actor} rank {rank} targets {targets:#x} command {command:#06x}\n  turns   {:?}\n  preview {:?}",
        &with.turns[..8],
        &with.preview_turns[..8]
    );
    assert!(actor < 20 && rank >= 1);
    assert_eq!(with.preview_turns[0].0, actor, "the chooser acts first");
    assert_eq!(with.turns[0].0, actor, "and it is its turn");
    // confirm the command (the window takes input once it has opened): the
    // target selection names its targets
    let mut targeted = None;
    let look = |g: *mut Game, seconds: f64, done: &mut dyn FnMut(&View) -> bool| -> bool {
        let until = Instant::now() + Duration::from_secs_f64(seconds);
        while Instant::now() < until {
            if done(&view(g)) {
                return true;
            }
            sleep(Duration::from_millis(15));
        }
        false
    };
    for _ in 0..30 {
        if look(g, 0.6, &mut |v| {
            targeted = v.preview.filter(|p| p.2 != 0);
            targeted.is_some()
        }) {
            break;
        }
        tap(g, 0x1c);
    }
    let (_, rank, targets, command) = targeted.expect("the target preview");
    eprintln!("target preview: rank {rank} targets {targets:#x} command {command:#06x}");
    assert_ne!(targets & 0x0ff0_0000, 0, "Attack aims at a monster");
    assert!((0x3000..0x4000).contains(&command), "{command:#x}");
    // confirm the target: the command runs
    let mut ran = false;
    for _ in 0..30 {
        tap(g, 0x1c);
        if look(g, 0.6, &mut |v| v.acting == actor) {
            ran = true;
            break;
        }
    }
    assert!(ran, "the command never ran");
    let v = view(g);
    eprintln!("acting: {} after {:?}", v.acting, &v.turns[..6]);
    assert_eq!(unsafe { ffxu_stop(g, 10.0) }, 1);
    std::mem::forget(guard);
    std::fs::remove_dir_all(scratch).unwrap();
}
