use super::*;
use std::ffi::{CStr, CString};
use std::path::Path;
use std::slice;
use std::thread::sleep;
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

unsafe extern "C" {
    fn ffxu_c_smoke() -> std::ffi::c_int;
}

#[test]
fn c_header_calls_the_library() {
    assert_eq!(unsafe { ffxu_c_smoke() }, 0);
}

#[test]
fn null_audio_handle_fills_silence() {
    let mut out = [0.5; 8];
    assert_eq!(
        unsafe { ffxu_audio_pull(ptr::null_mut(), out.as_mut_ptr(), 4) },
        0
    );
    assert_eq!(out, [0.0; 8]);
}

fn text(g: *mut Game, f: unsafe extern "C" fn(*mut Game, *mut c_char, u32) -> i32) -> String {
    let mut bytes = vec![0; 8192];
    let len = unsafe { f(g, bytes.as_mut_ptr(), bytes.len() as u32) };
    assert!((0..8192).contains(&len));
    unsafe { CStr::from_ptr(bytes.as_ptr()) }
        .to_string_lossy()
        .into_owned()
}

fn wait_for(g: *mut Game, mut ready: impl FnMut() -> bool) {
    let deadline = Instant::now() + Duration::from_secs(45);
    while !ready() {
        assert_eq!(unsafe { ffxu_is_running(g) }, 1, "{}", text(g, ffxu_state));
        assert!(Instant::now() < deadline, "{}", text(g, ffxu_state));
        sleep(Duration::from_millis(15));
    }
}

// The host platform is process-lifetime, so these checks use one boot.
#[test]
fn headless_real_clock_and_besaid_devsave() {
    let Ok(dir) = std::env::var("FFX_GAME_DIR") else {
        eprintln!("skipping headless test (FFX_GAME_DIR is unset)");
        return;
    };
    assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    let time = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap()
        .as_nanos();
    let docs = Path::new(env!("CARGO_MANIFEST_DIR")).join(format!(
        "../../.scratch/native/test-{}-{time}",
        std::process::id()
    ));
    // Normalize the relative components before calling the ABI.
    let root = Path::new(env!("CARGO_MANIFEST_DIR"))
        .parent()
        .unwrap()
        .parent()
        .unwrap();
    let data = root.join(".scratch/native").join(docs.file_name().unwrap());
    let docs = data.join("documents");
    let dir = CString::new(dir).unwrap();
    let path = CString::new(docs.to_str().unwrap()).unwrap();
    let mut error = [0; 512];
    let g = unsafe { ffxu_start(dir.as_ptr(), path.as_ptr(), error.as_mut_ptr(), 512) };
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
    assert!(unsafe { ffxu_start(dir.as_ptr(), path.as_ptr(), error.as_mut_ptr(), 512) }.is_null());
    wait_for(g, || {
        let s: serde_json::Value = serde_json::from_str(&text(g, ffxu_state)).unwrap();
        s["event_frame"].as_u64().is_some_and(|n| n > 5) && unsafe { ffxu_snapshot_update(g) } > 30
    });
    let mut prev = Buf::default();
    let mut curr = Buf::default();
    let mut meta = [0; 512];
    let n = unsafe { ffxu_snapshots_held(g, &mut prev, &mut curr, meta.as_mut_ptr(), 512) };
    assert!(n > 0 && n < 512);
    let json: serde_json::Value =
        serde_json::from_slice(unsafe { CStr::from_ptr(meta.as_ptr()) }.to_bytes()).unwrap();
    let packet = unsafe { slice::from_raw_parts(curr.ptr, curr.len as usize) };
    assert_eq!(&packet[..4], b"FFXS");
    assert_eq!(
        json["update"],
        u32::from_le_bytes(packet[8..12].try_into().unwrap())
    );
    use crate::abi::saves::{ffxu_request_save_pack, ffxu_take_save_pack};
    let mut packed = [0_u8; 0x6900];
    let mut metadata = [0; 1024];
    let mut take_pack = || unsafe {
        ffxu_take_save_pack(
            g,
            packed.as_mut_ptr(),
            packed.len() as u32,
            metadata.as_mut_ptr(),
            metadata.len() as u32,
        )
    };
    assert_eq!(unsafe { ffxu_request_save_pack(g) }, 1);
    wait_for(g, || match take_pack() {
        0 => false,
        -1 => true,
        other => panic!("title unexpectedly packed a field save: {other}"),
    });
    assert_eq!(unsafe { ffxu_request_devsave(g, 7) }, 1);
    let mut reply = String::new();
    wait_for(g, || {
        reply = text(g, ffxu_request_results);
        reply.contains("developer save 7") || reply.contains("err ")
    });
    eprintln!("DevSave(7): {reply}");
    assert!(!reply.contains("err "));
    wait_for(g, || {
        let s: serde_json::Value = serde_json::from_str(&text(g, ffxu_state)).unwrap();
        s["map"] == 0x46 && s["event_frame"].as_u64().is_some_and(|n| n > 30)
    });
    assert_eq!(unsafe { ffxu_request_save_pack(g) }, 1);
    wait_for(g, || match take_pack() {
        0 => false,
        1 => true,
        other => panic!("Besaid did not pack a save: {other}"),
    });
    assert_eq!(u16::from_le_bytes([packed[0xfa], packed[0xfb]]), 0x46);
    assert_eq!(
        u16::from_le_bytes([packed[0xf8], packed[0xf9]]),
        u16::from(packed[0x4c])
    );
    assert_eq!(&packed[0x1a..0x1c], &packed[0x64f4..0x64f6]);
    let summary: serde_json::Value =
        serde_json::from_slice(unsafe { CStr::from_ptr(metadata.as_ptr()) }.to_bytes()).unwrap();
    assert_eq!(summary["map"], 0x46);
    // Lane R1: the effect hooks are in, and a walk on the beach gives footsteps.
    assert_eq!(crate::abi::fx_hooks(), 15);
    unsafe {
        ffxu_set_focus(g, 1);
        ffxu_scan_input(g, 0xc8, 1);
    }
    let mut steps = Vec::new();
    wait_for(g, || {
        let mut held = Buf::default();
        if unsafe { crate::abi::fx_events(g, &mut held) } == 1 {
            steps.extend_from_slice(unsafe { slice::from_raw_parts(held.ptr, held.len as usize) });
        }
        steps.len() >= 2 * 48
    });
    unsafe { ffxu_scan_input(g, 0xc8, 0) };
    let word = |i: usize| u32::from_le_bytes(steps[4 * i..4 * i + 4].try_into().unwrap());
    eprintln!(
        "footstep: slot {} id {:#x} sound kind {} id {:#x} ground {:#x} table {:#x} at {:?}",
        word(2) as i32,
        word(3),
        word(4),
        word(5),
        word(6),
        word(7),
        [word(8), word(9), word(10)].map(f32::from_bits)
    );
    assert_eq!(steps.len() % 48, 0);
    assert_eq!(word(0), 1);
    assert!((word(2) as i32) >= 0 && word(1) > 0);
    assert!(
        [word(8), word(9), word(10)]
            .iter()
            .all(|w| f32::from_bits(*w).is_finite())
    );
    let mut held = Buf::default();
    let update = unsafe { ffxu_snapshot_update(g) };
    let _ = unsafe { crate::abi::fx_draw_owners(g, update, &mut held) };
    assert_eq!(held.len % 4, 0);
    // A setter is accepted synchronously, but completion is reported by the
    // game-thread observer at the next frame boundary.
    let party = [0, 1, 2, 3, 4, 5, 6, 0xff];
    assert_eq!(unsafe { ffxu_set_battle_party(g, party.as_ptr(), 8) }, 1);
    wait_for(g, || {
        text(g, ffxu_request_results).contains("battle party updated")
    });
    // Measure after the map has reached steady state, not during data loading.
    let a = unsafe { ffxu_snapshot_update(g) };
    assert!(a >= 0);
    let start = Instant::now();
    sleep(Duration::from_secs(2));
    let b = unsafe { ffxu_snapshot_update(g) };
    let rate = (b - a) as f64 / start.elapsed().as_secs_f64();
    eprintln!("headless real clock: {a} -> {b} ({rate:.1} updates/s)");
    assert_eq!(unsafe { ffxu_set_fast(g, 1) }, 1);
    let a = unsafe { ffxu_snapshot_update(g) };
    let start = Instant::now();
    sleep(Duration::from_secs(2));
    let b = unsafe { ffxu_snapshot_update(g) };
    let fast_rate = (b - a) as f64 / start.elapsed().as_secs_f64();
    eprintln!("Besaid fast: {a} -> {b} ({fast_rate:.1} updates/s)");
    assert!(b > a, "fast mode stalled snapshot publishing");
    assert_eq!(unsafe { ffxu_set_fast(g, 0) }, 1);
    assert!((24.0..=36.0).contains(&rate));
    let parked = || unsafe { ffxu_is_paused(g) } == 1;
    let update = || unsafe { ffxu_snapshot_update(g) };
    assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
    wait_for(g, parked);
    let held = update();
    sleep(Duration::from_secs(5));
    assert_eq!(update(), held);
    assert!(unsafe { g.as_mut().unwrap() }.enqueue_boundary_job(|exec| {
        assert!(exec.is_main());
        Ok("boundary job completed".into())
    }));
    wait_for(g, || parked() && update() == held + 1);
    assert_eq!(
        text(g, ffxu_request_results),
        r#"["boundary job completed"]"#
    );
    assert_eq!(text(g, ffxu_request_results), "[]");
    assert_eq!(unsafe { ffxu_step(g, 5) }, 1);
    wait_for(g, || parked() && update() == held + 6);
    sleep(Duration::from_millis(100));
    assert_eq!(update(), held + 6);
    assert_eq!(unsafe { ffxu_set_paused(g, 0) }, 1);
    sleep(Duration::from_secs(1));
    let resumed = update() - held - 6;
    eprintln!("resumed after hold/step: {resumed} updates in one second");
    assert!((10..=36).contains(&resumed));

    use crate::abi::saves::{ffxu_request_load_pack, ffxu_save_book, ffxu_take_save_load};
    let anywhere = data.join("anywhere");
    assert_eq!(unsafe { ffxu_save_book(g) }, 0);
    assert_eq!(
        unsafe { ffxu_request_load_pack(g, packed.as_ptr(), 12, 1) },
        0
    );
    let fingerprint = || {
        fn walk(path: &Path, files: &mut Vec<(std::path::PathBuf, Vec<u8>)>) {
            for child in std::fs::read_dir(path).unwrap() {
                let path = child.unwrap().path();
                if path.is_dir() {
                    walk(&path, files);
                } else {
                    files.push((path.clone(), std::fs::read(path).unwrap()));
                }
            }
        }
        let mut files = Vec::new();
        walk(&docs, &mut files);
        files.sort();
        files
    };
    let classic_before = fingerprint();
    let mut broken = packed;
    broken[0x200] ^= 1;
    assert_eq!(
        unsafe { ffxu_request_load_pack(g, broken.as_ptr(), broken.len() as u32, 1) },
        1
    );
    let mut load_code = 0;
    let mut reply = [0; 1024];
    let mut take_load = || {
        load_code = unsafe { ffxu_take_save_load(g, reply.as_mut_ptr(), reply.len() as u32) };
        load_code != 0
    };
    wait_for(g, &mut take_load);
    assert_eq!(load_code, -1);
    assert_eq!(unsafe { ffxu_save_book(g) }, 0);
    let result = unsafe { CStr::from_ptr(reply.as_ptr()) }.to_string_lossy();
    assert!(result.contains("CRC"), "{result}");
    assert_eq!(
        unsafe { ffxu_request_load_pack(g, packed.as_ptr(), packed.len() as u32, 1) },
        1
    );
    wait_for(g, || {
        load_code = unsafe { ffxu_take_save_load(g, reply.as_mut_ptr(), reply.len() as u32) };
        load_code != 0
    });
    let result = unsafe { CStr::from_ptr(reply.as_ptr()) }.to_string_lossy();
    assert_eq!(load_code, 1, "{result}");
    assert_eq!(unsafe { ffxu_save_book(g) }, 1);
    wait_for(g, || anywhere.join("ffx_000").is_file());
    assert_eq!(fingerprint(), classic_before);
    let anywhere_auto_path = anywhere.join("ffx_000");
    let anywhere_auto = std::fs::read(&anywhere_auto_path).unwrap();
    assert_eq!(anywhere_auto.len(), 0x6900);
    let fresh_pack = crate::abi::saves::BESAID_PACK_AT_AUTOSAVE
        .lock()
        .unwrap()
        .take()
        .expect("pack at the stock autosave boundary")
        .unwrap();
    let differing: Vec<_> = (4..0x6900)
        .filter(|&i| fresh_pack[i] != anywhere_auto[i])
        .collect();
    assert!(
        differing.is_empty(),
        "fresh map pack differs from stock autosave at {differing:x?}"
    );
    assert_eq!(std::fs::read(&anywhere_auto_path).unwrap(), anywhere_auto);
    assert_eq!(
        u16::from_le_bytes([anywhere_auto[0xfa], anywhere_auto[0xfb]]),
        70
    );
    assert_eq!(
        u16::from_le_bytes([anywhere_auto[0xf8], anywhere_auto[0xf9]]),
        2
    );
    assert_eq!(&anywhere_auto[0x14..0x18], &packed[0x14..0x18], "gil");
    assert_eq!(&anywhere_auto[5..12], &packed[5..12], "party");
    assert_eq!(
        &anywhere_auto[0x58..0x60],
        &packed[0x58..0x60],
        "event flags"
    );
    eprintln!(
        "B14 book switch: anywhere/ffx_000 exists at map 70 entrance 2, all classic files byte-identical"
    );
    let classic_auto =
        docs.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster/FINAL FANTASY X/ffx_000");
    assert_eq!(
        unsafe { ffxu_request_load_pack(g, packed.as_ptr(), packed.len() as u32, 0) },
        1
    );
    wait_for(g, || {
        load_code = unsafe { ffxu_take_save_load(g, reply.as_mut_ptr(), reply.len() as u32) };
        load_code != 0
    });
    let result = unsafe { CStr::from_ptr(reply.as_ptr()) }.to_string_lossy();
    assert_eq!(load_code, 1, "{result}");
    assert_eq!(unsafe { ffxu_save_book(g) }, 0);
    wait_for(g, || {
        std::fs::metadata(&classic_auto).is_ok_and(|m| m.len() == 0x6900)
    });
    assert_eq!(
        std::fs::read(anywhere.join("ffx_000")).unwrap(),
        anywhere_auto
    );
    assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
    wait_for(g, parked);
    let stopping = Instant::now();
    assert_eq!(unsafe { ffxu_stop(g, 10.0) }, 1);
    assert!(stopping.elapsed() < Duration::from_millis(2200));
    std::mem::forget(guard);
    std::fs::remove_dir_all(docs).unwrap();
}
