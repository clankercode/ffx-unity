use super::*;
use std::ffi::{CStr, CString};
use std::path::Path;
use std::slice;
use std::sync::Arc;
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

/// The game's own frame pacing, sampled at each boundary after the park
/// has released it (observers run in order), so a hold shows up the way
/// the next updates see it.
#[derive(Clone, Copy, Debug)]
struct PacingSample {
    update: u32,
    /// `Phyre_PTimerWin32_GetTime`'s seconds.
    clock: f64,
    /// Game time since `g_FrameLimiterLast`: how far behind the limiter is.
    limiter_lag: f64,
    /// This update's step (`app +0x24`, `PApplication::frame`): the `dt`
    /// `updateFFX` hands `Sg_FrameSync`.
    step: f32,
    /// `Sg_FrameSync`'s v-blank count (`0x012fb7f0`): +2 a world tick.
    vblanks: u32,
}

struct Pacing {
    samples: Arc<std::sync::Mutex<Vec<PacingSample>>>,
    shared: Arc<ffx_host::exec::Shared>,
}

impl Pacing {
    fn mem(shared: &ffx_host::exec::Shared) -> ffx_host::arena::ArenaMem {
        ffx_host::arena::ArenaMem {
            arena: Arc::clone(shared.arena()),
        }
    }

    fn observe(shared: &Arc<ffx_host::exec::Shared>) -> Self {
        use ffx_bridge::Mem as _;
        let samples = Arc::new(std::sync::Mutex::new(Vec::new()));
        let (into, weak) = (Arc::clone(&samples), Arc::downgrade(shared));
        shared.observers.add(Arc::new(move |_| {
            let Some(s) = weak.upgrade() else { return };
            let mem = Self::mem(&s);
            let app = s.clock.app.load(std::sync::atomic::Ordering::Acquire);
            let clock = s.clock.now();
            let since_start = clock - mem.read::<f64>(0x00c9_0278);
            into.lock().unwrap().push(PacingSample {
                update: s.clock.frame(),
                clock,
                limiter_lag: since_start - mem.read::<f64>(0x00cc_9d00),
                step: mem.read(app + 0x24),
                vblanks: mem.read(0x012f_b7f0),
            });
        }));
        Self {
            samples,
            shared: Arc::clone(shared),
        }
    }

    /// `g_TkTotalSyncVCounter`: the vsync thread's count, real time.
    fn vsyncs(&self) -> u32 {
        use ffx_bridge::Mem as _;
        Self::mem(&self.shared).read(0x0133_0210)
    }

    /// No update from `from` on caught up with the time it was held. A hold
    /// counted as game time gives the next update a step of the whole hold
    /// (`Sg_FrameSync` caps it at 0.3 s: 9 world ticks) and leaves the
    /// limiter that far behind; a busy host's slow frames (the original's
    /// own catch-up) stay well below that.
    fn check_no_catch_up(&self, from: i64) {
        let samples = self.samples.lock().unwrap().clone();
        let after: Vec<_> = samples
            .iter()
            .filter(|s| i64::from(s.update) >= from)
            .collect();
        assert!(after.len() > 20, "{after:?}");
        for pair in after.windows(2) {
            let (a, b) = (pair[0], pair[1]);
            let ticks = b.vblanks.wrapping_sub(a.vblanks) / 2;
            eprintln!(
                "update {}: step {:.3} s, {ticks} tick(s), limiter lag {:.3} s, clock +{:.3} s",
                a.update,
                a.step,
                a.limiter_lag,
                b.clock - a.clock
            );
            assert_eq!(b.update, a.update + 1, "{a:?} {b:?}");
            assert!(a.step < 0.25, "update {} stepped {} s", a.update, a.step);
            assert!(ticks < 9, "update {} ran {ticks} world ticks", a.update);
            assert!(a.limiter_lag < 0.25, "{a:?}");
        }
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
    let docs = root.join(".scratch/native").join(docs.file_name().unwrap());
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
    assert_eq!(unsafe { ffxu_request_devsave(g, 7) }, 1);
    let mut reply = String::new();
    wait_for(g, || {
        reply = text(g, ffxu_request_results);
        reply != "[]"
    });
    eprintln!("DevSave(7): {reply}");
    assert!(!reply.contains("err "));
    wait_for(g, || {
        let s: serde_json::Value = serde_json::from_str(&text(g, ffxu_state)).unwrap();
        s["map"] == 0x46 && s["event_frame"].as_u64().is_some_and(|n| n > 30)
    });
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
    let shared = unsafe { g.as_ref().unwrap() }.shared().unwrap();
    let pacing = Pacing::observe(&shared);
    let parked = || unsafe { ffxu_is_paused(g) } == 1;
    let update = || unsafe { ffxu_snapshot_update(g) };
    assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
    wait_for(g, parked);
    let held = update();
    let (vsyncs, clock) = (pacing.vsyncs(), shared.clock.now());
    sleep(Duration::from_secs(5));
    assert_eq!(update(), held);
    let (vsyncs, clock) = (pacing.vsyncs() - vsyncs, shared.clock.now() - clock);
    eprintln!("parked {clock:.2} s: the vsync thread counted {vsyncs}");
    assert!(f64::from(vsyncs) <= clock * 59.94 * 1.1 + 10.0);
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
    // A panicking job is contained on the game thread and reported.
    assert!(unsafe { g.as_mut().unwrap() }.enqueue_boundary_job(|_| panic!("boundary job probe")));
    wait_for(g, || parked() && update() == held + 2);
    assert_eq!(
        text(g, ffxu_request_results),
        r#"["err boundary job panicked"]"#
    );
    assert_eq!(unsafe { ffxu_step(g, 5) }, 1);
    wait_for(g, || parked() && update() == held + 7);
    sleep(Duration::from_millis(100));
    assert_eq!(update(), held + 7);
    // Single steps far apart: each update still gets one frame's time.
    for n in [8, 9] {
        sleep(Duration::from_secs(1));
        assert_eq!(unsafe { ffxu_step(g, 1) }, 1);
        wait_for(g, || parked() && update() == held + n);
    }
    assert_eq!(unsafe { ffxu_set_paused(g, 0) }, 1);
    sleep(Duration::from_secs(1));
    let resumed = update() - held - 9;
    eprintln!("resumed after hold/step: {resumed} updates in one second");
    assert!((10..=36).contains(&resumed));
    pacing.check_no_catch_up(held);
    assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
    wait_for(g, parked);
    let stopping = Instant::now();
    assert_eq!(unsafe { ffxu_stop(g, 10.0) }, 1);
    assert!(stopping.elapsed() < Duration::from_millis(2200));
    std::mem::forget(guard);
    std::fs::remove_dir_all(docs).unwrap();
}
