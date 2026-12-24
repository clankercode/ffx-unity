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
    // smoke.c asks what a library nobody has used yet answers (no archive is open), and sets process-wide settings.
    // The other tests open the game's archive and change the same settings, so it runs in a process of its own.
    if !crate::test_support::alone("abi::core::tests::c_header_calls_the_library") {
        return;
    }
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

fn state(g: *mut Game) -> serde_json::Value {
    serde_json::from_str(&text(g, ffxu_state)).unwrap()
}

/// Lane B468: whether a move that answered in update `answered` has landed in `map`, with more than
/// `frames` frames of its own scene. A developer save, a load or a map jump answers in the update
/// that copies the save block or queues the jump; that same update's step resets the event frame,
/// and only the update's end advances `updates`. So the state read with the answer already names
/// the new map but still counts the old scene's frames: map and frame alone can pass inside the
/// answering update.
///
/// `answered` must be at least the update that answered, never less. Read `updates` with the
/// answer, or right after the request and add one (the update that answers is that one or the
/// next). A read from before the request is no anchor: under load the ask can be any number of
/// updates late, and the wait passes inside the window again.
///
/// One state read is several: `ffxu_state` reads `updates` first, then the map and the event
/// frame. Torn across the answering update, it reports an older update with newer frames, which
/// this rule refuses; read the other way round, a descheduled reader would land in the window.
fn landed(s: &serde_json::Value, map: u64, answered: u64, frames: u64) -> bool {
    s["map"] == map
        && s["updates"].as_u64().is_some_and(|n| n > answered)
        && s["event_frame"].as_u64().is_some_and(|n| n > frames)
}

#[test]
fn a_move_lands_after_the_update_that_answered_it() {
    let sample = |map: u64, updates: u64, frame: u64| {
        serde_json::json!({ "map": map, "updates": updates, "event_frame": frame })
    };
    // Read with the answer to developer save 7: Besaid saved, the title's frames still counted.
    assert!(!landed(&sample(0x46, 63, 54), 0x46, 63, 30));
    // The answering update is over and the counter belongs to Besaid: too early in its frames.
    assert!(!landed(&sample(0x46, 64, 0), 0x46, 63, 30));
    assert!(landed(&sample(0x46, 94, 31), 0x46, 63, 30));
    assert!(!landed(&sample(0x46, 94, 30), 0x46, 63, 30));
    assert!(!landed(&sample(0x17, 94, 31), 0x46, 63, 30));
    // Asked without the answer: read after the request, plus one. The request's own update may be
    // the one that answers, so that update must not count as landed either.
    assert!(!landed(&sample(0x46, 63, 54), 0x46, 62 + 1, 30));
    assert!(!landed(&sample(0x46, 63, 54), 0x46, 63 + 1, 30));
    // A read from before the request is no anchor. Asked two updates after that read (a slow test
    // thread), the window state passes it, with no save allowed there.
    assert!(landed(&sample(0x46, 63, 54), 0x46, 60 + 1, 30));
}

fn wait_for(g: *mut Game, mut ready: impl FnMut() -> bool) {
    let deadline = Instant::now() + Duration::from_secs(45);
    while !ready() {
        assert_eq!(unsafe { ffxu_is_running(g) }, 1, "{}", text(g, ffxu_state));
        assert!(Instant::now() < deadline, "{}", text(g, ffxu_state));
        sleep(Duration::from_millis(15));
    }
}

/// The fields a lane B468 arrival wait fails on (the whole state is kilobytes).
fn arrival(g: *mut Game) -> String {
    let s = state(g);
    format!(
        "map {} updates {} event_frame {}{}",
        s["map"],
        s["updates"],
        s["event_frame"],
        s.get("stopped")
            .and_then(|why| why.as_str())
            .map_or_else(String::new, |why| format!(" stopped: {why}"))
    )
}

/// Lane B468: `wait_for` whose failure names the wait and the fields it hung on.
fn wait_to(g: *mut Game, what: &str, mut ready: impl FnMut() -> bool) {
    let deadline = Instant::now() + Duration::from_secs(45);
    while !ready() {
        assert_eq!(unsafe { ffxu_is_running(g) }, 1, "{what}: the game stopped ({})", arrival(g));
        assert!(Instant::now() < deadline, "{what}: not after 45 s ({})", arrival(g));
        sleep(Duration::from_millis(15));
    }
}

// On a real Besaid scene, exercise the capture callback with both predicate results.
// Restore the scene counters before resuming the normal game update.
fn check_besaid_glow_order(g: *mut Game) {
    use crate::abi::classic::{ffxu_effect_draws_held, ffxu_effect_draws_with_topology_held};
    use ffx_host::table::{Args, Conv};
    use ffx_host::vfx::{DRAW_MOST_VFX, MAGIC_ID};
    let (tx, rx) = std::sync::mpsc::channel();
    assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
    wait_for(g, || unsafe { ffxu_is_paused(g) } == 1);
    let mut previous = None;
    for (counter, other_counter, magic, expected) in [
        (0_i32, 0_i32, u32::MAX, 0),
        (1, 0, u32::MAX, 1),
        (-1, 1, u32::MAX, 1),
        (1, 1, 0x2b9, 0),
    ] {
        let tx = tx.clone();
        let (checked, resume) = std::sync::mpsc::channel();
        assert!(unsafe { &mut *g }.enqueue_boundary_job(move |exec| {
            let arena = Arc::clone(exec.arena());
            let word = |at| {
                let mut bytes = [0; 4];
                assert!(arena.is_mapped(at, 4));
                arena.read_bytes(at, &mut bytes);
                bytes
            };
            let scene = u32::from_le_bytes(word(0x00cc_b9d8));
            let args = Args {
                ecx: scene,
                ..Args::default()
            };
            let at = scene + 0xfb60;
            let other = scene + 0xfb74;
            let saved = (word(at), word(other), word(MAGIC_ID));
            arena.write_bytes(at, &counter.to_le_bytes());
            arena.write_bytes(other, &other_counter.to_le_bytes());
            arena.write_bytes(MAGIC_ID, &magic.to_le_bytes());
            let result = exec.call(DRAW_MOST_VFX, Conv::Thiscall, &args);
            arena.write_bytes(at, &saved.0);
            arena.write_bytes(other, &saved.1);
            arena.write_bytes(MAGIC_ID, &saved.2);
            result.map_err(|e| e.to_string())?;
            let shared = exec.shared();
            let frame = shared.vfx.latest().ok_or("no Besaid FXDR frame")?;
            // A different capture at the same ordinal must not inherit the bit.
            let unrelated = Arc::new(frame.as_ref().clone());
            assert!(crate::fxglow::encode(&unrelated).is_none());
            tx.send(frame.update).map_err(|e| e.to_string())?;
            resume
                .recv_timeout(Duration::from_secs(10))
                .map_err(|e| e.to_string())?;
            Ok("Besaid captured a test glow-order frame".into())
        }));
        let update = rx
            .recv_timeout(Duration::from_secs(10))
            .expect("Besaid FXDR callback");
        let read_glow = |requested: i64| {
            let mut buf = Buf::default();
            assert_eq!(unsafe { ffxu_effect_draws_held(g, requested, &mut buf) }, 1);
            let bytes = unsafe { slice::from_raw_parts(buf.ptr, buf.len as usize) }.to_vec();
            let mut kinds = Buf::default();
            assert_eq!(
                unsafe { ffxu_effect_draws_with_topology_held(g, requested, &mut buf, &mut kinds) },
                1
            );
            assert_eq!(
                unsafe { slice::from_raw_parts(buf.ptr, buf.len as usize) },
                bytes
            );
            assert_eq!(
                kinds.len,
                u32::from_le_bytes(bytes[20..24].try_into().unwrap())
            );
            assert_eq!(&bytes[..4], b"FXDR");
            (
                u32::from_le_bytes(bytes[8..12].try_into().unwrap()),
                u16::from_le_bytes(bytes[6..8].try_into().unwrap()) & 1,
            )
        };
        assert_eq!(
            read_glow(i64::from(update)),
            (update, expected),
            "FXDR glow order for scene counter {counter}"
        );
        if let Some((prev_update, prev_order)) = previous {
            assert_ne!(prev_update, update, "expected different updates");
            assert_eq!(
                read_glow(i64::from(prev_update)),
                (prev_update, prev_order),
                "older retained FXDR must keep its own flag"
            );
        }
        assert_eq!(
            read_glow(i64::from(u32::MAX)),
            (update, expected),
            "a fallback FXDR must carry the returned frame's flag"
        );
        previous = Some((update, expected));
        checked.send(()).unwrap();
        wait_for(g, || unsafe { ffxu_is_paused(g) } == 1);
    }
    assert_eq!(unsafe { ffxu_set_paused(g, 0) }, 1);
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

/// The save's play time in seconds (`g_SaveData +0xbc`): the vsync
/// thread's `Atel_PlayTimeUpdate_0086ca20` counts it from app time.
const PLAY_TIME: u32 = 0x0112_ca90 + 0xbc;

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

    fn play_time(&self) -> u32 {
        use ffx_bridge::Mem as _;
        Self::mem(&self.shared).read(PLAY_TIME)
    }

    /// The updates right after each release (`released`) did not catch up
    /// with the time held before them. A hold counted as game time gives
    /// that update a step of the whole hold (at least the second the test
    /// waits; `Sg_FrameSync` caps it at 0.3 s: 9 world ticks) and leaves
    /// the limiter that far behind. Updates elsewhere are not checked: a
    /// busy host's slow frames get the original's own catch-up.
    fn check_no_catch_up(&self, released: &[u32]) {
        let samples = self.samples.lock().unwrap().clone();
        for &update in released {
            let at = samples.iter().position(|s| s.update == update);
            let (a, b) = at
                .and_then(|i| Some((samples[i], *samples.get(i + 1)?)))
                .unwrap_or_else(|| panic!("no samples of update {update}: {samples:?}"));
            let ticks = b.vblanks.wrapping_sub(a.vblanks) / 2;
            eprintln!(
                "update {}: step {:.3} s, {ticks} tick(s), limiter lag {:.3} s, clock +{:.3} s",
                a.update,
                a.step,
                a.limiter_lag,
                b.clock - a.clock
            );
            assert_eq!(b.update, a.update + 1, "{a:?} {b:?}");
            assert!(a.step < 0.5, "update {} stepped {} s", a.update, a.step);
            assert!(ticks < 9, "update {} ran {ticks} world ticks", a.update);
            assert!(a.limiter_lag < 0.5, "{a:?}");
        }
    }
}

// The host platform is process-lifetime, so these checks use one boot.
/// Lane B69: hidden, the game keeps its update rate while the draw's leaves
/// are skipped; shown again, nothing more is skipped.
/// This process's CPU (utime + stime) per thread name over `span`, as
/// "name %, ..." (% of one core), busiest first (lane B69's evidence).
fn thread_cpu(span: Duration) -> String {
    fn ticks() -> std::collections::HashMap<String, u64> {
        let mut out = std::collections::HashMap::new();
        for e in std::fs::read_dir("/proc/self/task").into_iter().flatten().flatten() {
            let Ok(stat) = std::fs::read_to_string(e.path().join("stat")) else { continue };
            let (Some(open), Some(close)) = (stat.find('('), stat.rfind(')')) else { continue };
            let f: Vec<&str> = stat[close + 2..].split(' ').collect();
            let t = f.get(11).and_then(|v| v.parse::<u64>().ok()).unwrap_or(0)
                + f.get(12).and_then(|v| v.parse::<u64>().ok()).unwrap_or(0);
            *out.entry(stat[open + 1..close].to_owned()).or_insert(0) += t;
        }
        out
    }
    let a = ticks();
    let start = Instant::now();
    sleep(span);
    let b = ticks();
    let dt = start.elapsed().as_secs_f64();
    let mut rows: Vec<(String, f64)> = b
        .iter()
        .map(|(k, v)| (k.clone(), (v - a.get(k).copied().unwrap_or(0)) as f64 / dt))
        .filter(|r| r.1 > 0.0)
        .collect();
    rows.sort_by(|x, y| y.1.total_cmp(&x.1));
    let total: f64 = rows.iter().map(|r| r.1).sum();
    let top: Vec<String> = rows.iter().take(5).map(|(k, v)| format!("{k} {v:.1}%")).collect();
    format!("total {total:.1}% ({})", top.join(", "))
}

fn check_hidden(g: *mut Game, shown_rate: f64) {
    let state = || -> serde_json::Value {
        serde_json::from_str(&text(g, ffxu_hidden_state)).unwrap()
    };
    let n = |v: &serde_json::Value, k: &str| v[k].as_u64().unwrap();
    let before = state();
    assert_eq!(before["asked"], false);
    let shown_cpu = thread_cpu(Duration::from_secs(2));
    assert_eq!(unsafe { ffxu_set_hidden(g, 1) }, 1);
    let first = unsafe { ffxu_snapshot_update(g) };
    wait_for(g, || unsafe { ffxu_snapshot_update(g) } >= first + 2);
    let a = unsafe { ffxu_snapshot_update(g) };
    let start = Instant::now();
    sleep(Duration::from_secs(2));
    let b = unsafe { ffxu_snapshot_update(g) };
    let rate = (b - a) as f64 / start.elapsed().as_secs_f64();
    let hidden = state();
    eprintln!("hidden: {a} -> {b} ({rate:.1} updates/s, shown {shown_rate:.1}); {hidden}");
    let hidden_cpu = thread_cpu(Duration::from_secs(2));
    eprintln!("CPU % of a core by thread, shown: {shown_cpu}");
    eprintln!("CPU % of a core by thread, hidden: {hidden_cpu}");
    assert!((24.0..=36.0).contains(&rate), "hidden kept the update rate: {rate}");
    assert!(n(&hidden, "frames") > n(&before, "frames") + 40);
    assert!(n(&hidden, "meshes") > n(&before, "meshes"), "mesh draws skipped");
    assert!(n(&hidden, "shadows") > n(&before, "shadows"), "shadow passes skipped");
    assert_eq!(unsafe { ffxu_set_hidden(g, 0) }, 1);
    let back = unsafe { ffxu_snapshot_update(g) };
    wait_for(g, || unsafe { ffxu_snapshot_update(g) } >= back + 2);
    let shown = state();
    sleep(Duration::from_millis(500));
    let later = state();
    assert_eq!(later["frame"], false);
    for k in ["frames", "fills", "meshes", "shadows"] {
        assert_eq!(n(&later, k), n(&shown, k), "{k} skipped while shown");
    }
}

#[test]
fn headless_real_clock_and_besaid_devsave() {
    let Some(dir) =
        crate::test_support::game_dir("abi::core::headless_real_clock_and_besaid_devsave")
    else {
        return;
    };
    let _one = crate::battle_sync::one_game(); // the battle tap's tests play games of their own
    let dir = dir.to_str().unwrap().to_owned();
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
    // B408: the FPS HUD's ticks/s reads this every display frame, so it must track the game's
    // ticks (`Sg_MainLoop` calls, 30 a second at 1×) without a state parse, and refuse null.
    assert_eq!(unsafe { ffxu_snapshot_tick(ptr::null_mut()) }, -1);
    wait_for(g, || unsafe { ffxu_snapshot_tick(g) } >= 30);
    let a = unsafe { ffxu_snapshot_tick(g) };
    let start = Instant::now();
    sleep(Duration::from_secs(1));
    let b = unsafe { ffxu_snapshot_tick(g) };
    let rate = (b - a) as f64 / start.elapsed().as_secs_f64();
    assert!((24.0..=36.0).contains(&rate), "ticks ran at 1x: {rate}");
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
    // Lane B468: a move's answer comes before the game has moved. The developer save is copied into
    // the save block in the update that answers; that same update's step jumps and resets the event
    // frame, and only its end advances `updates`. A state read in between already says Besaid but
    // still counts the title's frames (over 30): the old wait for "map 0x46 and 30 frames" passed
    // there, the pack ran before Besaid gives control, and the game refused it (release 214:
    // "Besaid did not pack a save: -1"). Hold that update open at its start, so the window is
    // always seen.
    assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
    wait_to(g, "parked before developer save 7", || unsafe { ffxu_is_paused(g) } == 1);
    // A read from before the request is no anchor: under load the ask can be any number of updates
    // late, and a wait hung on that read passes inside the window again. Step two updates here, so
    // the test thread need not be slow to show it.
    let before_the_ask = state(g)["updates"].as_u64().unwrap();
    assert_eq!(unsafe { ffxu_step(g, 2) }, 1);
    wait_to(g, "two updates stepped", || {
        (unsafe { ffxu_is_paused(g) } == 1)
            && state(g)["updates"].as_u64().is_some_and(|n| n >= before_the_ask + 2)
    });
    assert_eq!(unsafe { ffxu_request_devsave(g, 7) }, 1);
    // Read after the request, plus one: the update that answers is this one or the next.
    let asked = state(g)["updates"].as_u64().unwrap();
    let (held_tx, held_rx) = std::sync::mpsc::channel::<()>();
    let (go_tx, go_rx) = std::sync::mpsc::channel::<()>();
    let game = g;
    assert!(unsafe { &mut *game }.enqueue_boundary_job(move |_| {
        held_tx.send(()).map_err(|e| e.to_string())?;
        go_rx.recv_timeout(Duration::from_secs(10)).map_err(|e| e.to_string())?;
        Ok("held the jump's update at its start".into())
    }));
    held_rx
        .recv_timeout(Duration::from_secs(45))
        .expect("the jump's update");
    let mut reply = String::new();
    wait_to(g, "developer save 7's reply", || {
        reply = text(g, ffxu_request_results);
        reply.contains("developer save 7") || reply.contains("err ")
    });
    eprintln!("DevSave(7): {reply}");
    assert!(!reply.contains("err "));
    // The window: Besaid in the save block, the title's frames on the counter, no save allowed.
    let held = state(g);
    assert_eq!(held["map"], 0x46, "{held}");
    assert!(held["event_frame"].as_u64().is_some_and(|n| n > 30), "{held}");
    assert_ne!(unsafe { ffxu_save_availability(g) }, 1, "{held}");
    let answered = held["updates"].as_u64().unwrap();
    eprintln!("the window: updates {answered}, asked at {asked}, read at {before_the_ask}");
    // Two anchors hold the window shut: with the answer, and after the request plus one.
    assert!(!landed(&held, 0x46, answered, 30), "{held}");
    assert!(!landed(&held, 0x46, asked + 1, 30), "{held} (asked at {asked})");
    // The read from before the request already passes, with no save allowed here: the old failure.
    assert!(landed(&held, 0x46, before_the_ask + 1, 30), "{held} (read at {before_the_ask})");
    go_tx.send(()).expect("the held update goes on");
    assert_eq!(unsafe { ffxu_set_paused(g, 0) }, 1);
    // Landed: the answering update is over and the game's own save rule allows a save here.
    wait_to(g, "Besaid landed with a save allowed", || {
        landed(&state(g), 0x46, answered, 30) && unsafe { ffxu_save_availability(g) } == 1
    });
    assert_eq!(unsafe { ffxu_request_save_pack(g) }, 1);
    wait_to(g, "Besaid's save pack", || {
        let took = unsafe {
            ffxu_take_save_pack(
                g,
                packed.as_mut_ptr(),
                packed.len() as u32,
                metadata.as_mut_ptr(),
                metadata.len() as u32,
            )
        };
        match took {
            0 => false,
            1 => true,
            other => panic!(
                "Besaid did not pack a save: {other} ({})",
                unsafe { CStr::from_ptr(metadata.as_ptr()) }.to_string_lossy()
            ),
        }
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
    check_besaid_glow_order(g);
    // Exercise the same reserve/handler path as a scripted save prompt, not
    // a frontend-made request. The native window remains open for the script
    // but the Flash save machine must never start.
    use crate::abi::saves::{ffxu_close_save_screen, ffxu_save_screen, ffxu_set_owned_save_screen};
    assert_eq!(unsafe { ffxu_set_owned_save_screen(g, 1) }, 1);
    assert!(unsafe { &mut *g }.enqueue_boundary_job(|exec| {
        exec.call_cdecl(0x0082_1750, &[0x4020_0000])
            .map_err(|e| e.to_string())?;
        Ok("stock save screen reserved".into())
    }));
    wait_for(g, || unsafe { ffxu_save_screen(g) } == 2);
    assert_eq!(unsafe { ffxu_request_save_pack(g) }, 1);
    let mut sphere_pack = [0; 0x6900];
    let mut sphere_metadata = [0; 1024];
    wait_for(g, || {
        match unsafe {
            ffxu_take_save_pack(
                g,
                sphere_pack.as_mut_ptr(),
                sphere_pack.len() as u32,
                sphere_metadata.as_mut_ptr(),
                sphere_metadata.len() as u32,
            )
        } {
            0 => false,
            1 => true,
            other => panic!("game-authorized save prompt did not pack: {other}"),
        }
    });
    assert_eq!(&sphere_pack[0xfa..0xfc], &packed[0xfa..0xfc]);
    // Lane B254 (sphere-load): a save sphere's script calls the game's
    // BackupEventJump (native 0x016f) with the sphere's own entrance before
    // the save menu opens; the game's writer keeps it, so the save loads at
    // the sphere. Do here what that native does with an entrance other than
    // the one used to enter (Besaid entered by 2), pack, and check the file
    // keeps it. The live script VM runs 0x016f as Rust (ffx-script's
    // `native_016f`), which never enters the table at 0x0085c430: it writes
    // +0xb8/+0xba and calls TkBackupEventJump (0x0088e800) itself, so do the
    // same rather than call 0x0085c430.
    let entered = u16::from_le_bytes([packed[0xf8], packed[0xf9]]);
    let sphere_entrance: u16 = if entered == 0 { 1 } else { 0 };
    let kept = Arc::new(std::sync::Mutex::new(Vec::new()));
    let kept_in = kept.clone();
    assert!(unsafe { &mut *g }.enqueue_boundary_job(move |exec| {
        use ffx_bridge::Mem as _;
        let record = exec.call_cdecl(0x0088_c830, &[]).map_err(|e| e.to_string())?;
        let mut before = vec![0u8; 0x18];
        exec.mem().read_bytes(record + 0xb8, &mut before);
        *kept_in.lock().unwrap() = before;
        let map = exec.mem().read::<u16>(record);
        let mut mem = exec.mem();
        mem.write(record + 0xb8, sphere_entrance);
        mem.write(record + 0xba, map);
        exec.call_cdecl(0x0088_e800, &[record]).map_err(|e| e.to_string())?;
        Ok("sphere BackupEventJump".into())
    }));
    wait_for(g, || text(g, ffxu_request_results).contains("sphere BackupEventJump"));
    assert_eq!(unsafe { ffxu_request_save_pack(g) }, 1);
    wait_for(g, || {
        match unsafe {
            ffxu_take_save_pack(
                g,
                sphere_pack.as_mut_ptr(),
                sphere_pack.len() as u32,
                sphere_metadata.as_mut_ptr(),
                sphere_metadata.len() as u32,
            )
        } {
            0 => false,
            1 => true,
            other => panic!("sphere save did not pack: {other}"),
        }
    });
    assert_eq!(&sphere_pack[0xfa..0xfc], &packed[0xfa..0xfc]);
    assert_eq!(
        u16::from_le_bytes([sphere_pack[0xf8], sphere_pack[0xf9]]),
        sphere_entrance,
        "a sphere save must load at the sphere's entrance, not the one used to enter"
    );
    let before = kept.lock().unwrap().clone();
    assert!(unsafe { &mut *g }.enqueue_boundary_job(move |exec| {
        use ffx_bridge::Mem as _;
        let record = exec.call_cdecl(0x0088_c830, &[]).map_err(|e| e.to_string())?;
        exec.mem().write_bytes(record + 0xb8, &before);
        Ok("sphere return point restored".into())
    }));
    wait_for(g, || text(g, ffxu_request_results).contains("sphere return point restored"));
    assert_eq!(unsafe { ffxu_close_save_screen(g) }, 1);
    wait_for(g, || unsafe { ffxu_save_screen(g) } == 0);
    // Lane R1: the effect hooks are in, and a walk on the beach gives footsteps.
    assert_eq!(crate::abi::fx_hooks(), 15);
    unsafe {
        ffxu_set_focus(g, 1);
        ffxu_scan_input(g, 0xc8, 1);
    }
    let mut steps = Vec::new();
    // An update's draw owners are stored before its snapshot can be read: a
    // frontend that reads snapshot U always finds owners(U) (asked the other
    // way round here, so a boundary between the two reads cannot fail it).
    let (mut checked, mut late) = (0u32, 0u32);
    wait_for(g, || {
        let mut held = Buf::default();
        if unsafe { crate::abi::fx_events(g, &mut held) } == 1 {
            steps.extend_from_slice(unsafe { slice::from_raw_parts(held.ptr, held.len as usize) });
        }
        let shown = unsafe { ffxu_snapshot_update(g) };
        let owned = crate::abi::fx_owned_update();
        if shown > 0 && owned >= 0 {
            checked += 1;
            late += u32::from(owned < shown);
        }
        steps.len() >= 2 * 48
    });
    unsafe { ffxu_scan_input(g, 0xc8, 0) };
    eprintln!("owners before snapshots: {checked} reads, {late} with the snapshot ahead");
    assert!(checked > 10, "{checked}");
    assert_eq!(late, 0, "a snapshot was readable before its draw owners");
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
    check_hidden(g, rate);
    let shared = unsafe { g.as_ref().unwrap() }.shared().unwrap();
    let pacing = Pacing::observe(&shared);
    let parked = || unsafe { ffxu_is_paused(g) } == 1;
    let update = || unsafe { ffxu_snapshot_update(g) };
    assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
    wait_for(g, parked);
    let held = update();
    let played = pacing.play_time();
    sleep(Duration::from_secs(5));
    assert_eq!(update(), held);
    // The park counts as play time, as the original's Esc menu does.
    let parked_play = pacing.play_time() - played;
    eprintln!("parked 5 s: play time +{parked_play} s");
    assert!((3..=7).contains(&parked_play), "{parked_play}");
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
    // Lane B545: a job for the parked frame runs on it. The game thread runs it where it parks,
    // and no update runs for it.
    assert!(unsafe { g.as_mut().unwrap() }.enqueue_park_job(|_| Ok("park job ran".into())));
    wait_for(g, || text(g, ffxu_request_results).contains("park job ran"));
    assert_eq!(text(g, ffxu_request_results), "[]");
    sleep(Duration::from_millis(150));
    assert!(parked() && update() == held + 2, "a park job ran no update: {}", arrival(g));
    // Lane B545: a Lua-eval write while paused is applied on the parked frame (no update), a
    // refused one is refused there too, and nothing else moved.
    unsafe { g.as_mut().unwrap().allow_dev_eval_for_test() };
    let word = |at: u32| {
        let mut bytes = [0_u8; 4];
        assert_eq!(
            unsafe { ffxu_eval_read(g, at, bytes.as_mut_ptr(), 4) },
            4,
            "{}",
            text(g, ffxu_last_error)
        );
        u32::from_le_bytes(bytes)
    };
    let write = |at: u32, bytes: [u8; 4]| {
        assert_eq!(
            unsafe { ffxu_eval_write(g, at, bytes.as_ptr(), 4) },
            1,
            "{}",
            text(g, ffxu_last_error)
        );
        let mut outcome = String::new();
        wait_to(g, "the eval write's outcome", || {
            outcome = text(g, ffxu_eval_write_result);
            !outcome.is_empty()
        });
        outcome
    };
    let header = 0x0040_0000_u32; // the image's DOS header: nothing reads it while the game runs
    let was = word(header);
    let mut changed = was.to_le_bytes();
    changed[3] ^= 0x01;
    let outcome = write(header, changed);
    eprintln!("eval write while parked: {outcome}");
    assert!(
        outcome.starts_with(&format!("eval write: 4 bytes @0x{header:08x} old=")),
        "{outcome}"
    );
    assert_eq!(word(header), u32::from_le_bytes(changed));
    let arena = Arc::clone(unsafe { g.as_ref().unwrap() }.shared().unwrap().arena());
    let unmapped = [0x1000_0000_u32, 0x2000_0000, 0x4000_0000, 0x8000_0000]
        .into_iter()
        .find(|at| !arena.is_mapped(*at, 4))
        .expect("an address inside the image range that is not mapped");
    let outcome = write(unmapped, changed);
    assert!(outcome.starts_with("eval write refused"), "{outcome}");
    assert_eq!(word(header), u32::from_le_bytes(changed), "the refused write wrote nothing");
    let outcome = write(header, was.to_le_bytes());
    assert!(outcome.starts_with("eval write: 4 bytes"), "{outcome}");
    assert_eq!(word(header), was);
    sleep(Duration::from_millis(150));
    assert!(parked() && update() == held + 2, "a paused eval write ran no update: {}", arrival(g));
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
    // Lane B545: while the game runs, an eval write is a boundary job as before: its outcome
    // comes at the next update's frame boundary.
    let outcome = write(header, changed);
    assert!(outcome.starts_with("eval write: 4 bytes"), "{outcome}");
    assert_eq!(word(header), u32::from_le_bytes(changed));
    let outcome = write(header, was.to_le_bytes());
    assert!(outcome.starts_with("eval write: 4 bytes"), "{outcome}");
    assert_eq!(word(header), was);
    // An update's step is taken before its boundary parks, so a park shows in
    // the next update: after the 5 s park, and after each step(1)'s second.
    let first = u32::try_from(held).unwrap();
    pacing.check_no_catch_up(&[first + 1, first + 8, first + 9]);
    // Play time goes on after the park (no freeze while app time catches up).
    let played = pacing.play_time();
    sleep(Duration::from_millis(3200));
    let after_play = pacing.play_time() - played;
    eprintln!("after the park: play time +{after_play} s in 3.2 s");
    assert!((2..=4).contains(&after_play), "{after_play}");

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
    // The empty-save guard (the owner's 0-byte autosave, 2026-12-04): every
    // write of the game's own is reported, and the slot's last good copy is
    // kept beside it before the writer's open empties the file. Both books.
    use crate::abi::saves::ffxu_take_save_guard;
    let guard_events = || -> Vec<serde_json::Value> {
        let mut events = [0; 4096];
        match unsafe { ffxu_take_save_guard(g, events.as_mut_ptr(), 4096) } {
            0 => Vec::new(),
            n => {
                assert!(n > 0, "save guard: {n}");
                serde_json::from_slice(unsafe { CStr::from_ptr(events.as_ptr()) }.to_bytes())
                    .unwrap()
            }
        }
    };
    let so_far = guard_events();
    for book in [0, 1] {
        assert!(
            so_far
                .iter()
                .any(|e| e["book"] == book && e["slot"] == 0 && e["kind"] == "saved"),
            "no autosave of book {book} reported: {so_far:?}"
        );
    }
    assert!(so_far.iter().all(|e| e["kind"] == "saved"), "{so_far:?}");
    assert_eq!(unsafe { ffxu_take_save_guard(g, std::ptr::null_mut(), 0) }, 0);
    for (book, auto) in [(0, &classic_auto), (1, &anywhere_auto_path)] {
        let before = std::fs::read(auto).unwrap();
        assert_eq!(
            unsafe { ffxu_request_load_pack(g, packed.as_ptr(), packed.len() as u32, book) },
            1
        );
        wait_for(g, || {
            load_code = unsafe { ffxu_take_save_load(g, reply.as_mut_ptr(), reply.len() as u32) };
            load_code != 0
        });
        assert_eq!(load_code, 1);
        let mut written = Vec::new();
        wait_for(g, || {
            written.extend(guard_events());
            !written.is_empty()
        });
        assert_eq!(written.len(), 1, "{written:?}");
        assert_eq!(written[0]["book"], book);
        assert_eq!(written[0]["slot"], 0);
        assert_eq!(written[0]["kind"], "saved");
        assert!(written[0]["playSeconds"].as_u64().is_some());
        let backup = auto.with_file_name("ffx_000.bak");
        assert_eq!(
            std::fs::read(&backup).unwrap(),
            before,
            "book {book}: the backup is the autosave as it was before this write"
        );
        assert_eq!(std::fs::metadata(auto).unwrap().len(), 0x6900);
        assert!(!auto.with_file_name("ffx_000.bak.tmp").exists());
        eprintln!(
            "save guard: book {book}: ffx_000.bak holds the previous autosave ({} bytes), event {}",
            before.len(),
            written[0]
        );
    }
    // A write that fails after its open emptied the slot (action 3): the
    // slot gets its last good copy back and the event says so.
    {
        let before = std::fs::read(&anywhere_auto_path).unwrap();
        assert_eq!(unsafe { ffxu_saves_test_hook(g, 3) }, 1);
        assert_eq!(
            unsafe { ffxu_request_load_pack(g, packed.as_ptr(), packed.len() as u32, 1) },
            1
        );
        wait_for(g, || {
            load_code = unsafe { ffxu_take_save_load(g, reply.as_mut_ptr(), reply.len() as u32) };
            load_code != 0
        });
        assert_eq!(load_code, 1);
        // Lane B468 (`landed`): read with the load's answer, which is the update that queued
        // the jump at the earliest. A read from before the request is no anchor (the ask can be
        // any number of updates late).
        let answered = state(g)["updates"].as_u64().unwrap();
        let mut written = Vec::new();
        wait_for(g, || {
            written.extend(guard_events());
            !written.is_empty()
        });
        assert_eq!(written.len(), 1, "{written:?}");
        assert_eq!(written[0]["kind"], "kept", "{written:?}");
        assert_eq!(written[0]["book"], 1);
        assert_eq!(written[0]["slot"], 0);
        assert_eq!(
            std::fs::read(&anywhere_auto_path).unwrap(),
            before,
            "the autosave from before the failed write is back"
        );
        eprintln!("save guard: a failed write kept the previous autosave: {}", written[0]);
        wait_to(g, "the failed write's load landed", || landed(&state(g), 0x46, answered, 30));
    }
    // The owner's bug (2026-12-04): Load refused on a title reached again
    // after play. The way back (a game over's: the title's first visit, the
    // logo, the opening, Start) leaves the title's previous map at the
    // opening's, not the logo's. Three titles: both books through the title's
    // own Load choice (FFXU holds the game's Load screen, as the player
    // does), then a load straight from the idle menu (`--loadpack`'s way).
    use crate::abi::saves::{ffxu_load_availability, ffxu_save_availability, ffxu_saves_test_hook};
    let state_map = || {
        let s: serde_json::Value = serde_json::from_str(&text(g, ffxu_state)).unwrap();
        (
            s["map"].as_u64().unwrap(),
            s["previous_map"].as_u64().unwrap(),
        )
    };
    let press = |scan: i64| {
        let update = || unsafe { ffxu_snapshot_update(g) };
        let from = update();
        unsafe { ffxu_scan_input(g, scan, 1) };
        wait_for(g, || update() >= from + 3);
        unsafe { ffxu_scan_input(g, scan, 0) };
        wait_for(g, || update() >= from + 6);
    };
    for (round, book, through_load_page) in [(1, 1, true), (2, 0, true), (3, 1, false)] {
        wait_for(g, || unsafe { ffxu_save_availability(g) } == 1);
        assert_eq!(unsafe { ffxu_load_availability(g) }, 1);
        let _ = text(g, ffxu_request_results);
        assert_eq!(unsafe { ffxu_saves_test_hook(g, 1) }, 1);
        // Still refused: the jump to the title is queued, then the title's
        // first visit and the opening run. Nothing is idle for seconds.
        assert_eq!(
            unsafe { ffxu_request_load_pack(g, packed.as_ptr(), packed.len() as u32, book) },
            1
        );
        wait_for(g, || {
            load_code = unsafe { ffxu_take_save_load(g, reply.as_mut_ptr(), reply.len() as u32) };
            load_code != 0
        });
        let refused = unsafe { CStr::from_ptr(reply.as_ptr()) }
            .to_string_lossy()
            .into_owned();
        assert_eq!(load_code, -1, "round {round}: {refused}");
        // The availability is the last boundary's: let one pass with the jump queued.
        let queued = unsafe { ffxu_snapshot_update(g) };
        wait_for(g, || unsafe { ffxu_snapshot_update(g) } >= queued + 2);
        let (start, mut tap, mut opening) = (Instant::now(), Instant::now(), false);
        let mut waits = std::collections::BTreeSet::new();
        while unsafe { ffxu_save_availability(g) } != 4 {
            assert_eq!(unsafe { ffxu_is_running(g) }, 1, "{}", text(g, ffxu_state));
            assert!(
                start.elapsed() < Duration::from_secs(150),
                "round {round}: no idle title (opening seen: {opening}): {}",
                text(g, ffxu_state)
            );
            waits.insert(unsafe { ffxu_load_availability(g) });
            // Start only once the opening runs, and never on the title itself.
            let (map, _) = state_map();
            opening |= map == 0x15d;
            if map == 0x15d && tap.elapsed() > Duration::from_millis(700) {
                tap = Instant::now();
                unsafe { ffxu_scan_input(g, 0x30, 1) };
                sleep(Duration::from_millis(100));
                unsafe { ffxu_scan_input(g, 0x30, 0) };
            }
            sleep(Duration::from_millis(15));
        }
        let (map, previous) = state_map();
        eprintln!(
            "title {round} after {:.0?}: map {map:#x}, previous map {previous:#x}, opening seen {opening}; \
             refused meanwhile: {refused:?}; load availability on the way: {waits:?}",
            start.elapsed()
        );
        assert_eq!(map, 0x17);
        assert_ne!(previous, 0x15c, "this title must not look like the first");
        assert!(!waits.contains(&1), "a title on its way in allowed a load");
        assert_eq!(unsafe { ffxu_load_availability(g) }, 1);
        assert_eq!(
            unsafe { ffxu_save_book(g) },
            0,
            "the title starts in Classic"
        );
        if through_load_page {
            // The title's cursor starts on Load: confirm opens the game's
            // Load screen, which FFXU holds (owned since the sphere check).
            sleep(Duration::from_millis(500));
            press(0x1c);
            wait_for(g, || unsafe { ffxu_save_screen(g) } == 1);
            sleep(Duration::from_millis(500));
            assert_eq!(unsafe { ffxu_load_availability(g) }, 1);
        }
        assert_eq!(
            unsafe { ffxu_request_load_pack(g, packed.as_ptr(), packed.len() as u32, book) },
            1
        );
        wait_for(g, || {
            load_code = unsafe { ffxu_take_save_load(g, reply.as_mut_ptr(), reply.len() as u32) };
            load_code != 0
        });
        let result = unsafe { CStr::from_ptr(reply.as_ptr()) }.to_string_lossy();
        eprintln!(
            "title {round}: load into book {book} ({}): {load_code} {result}",
            if through_load_page {
                "the title's Load screen"
            } else {
                "the idle title menu"
            }
        );
        assert_eq!(load_code, 1, "round {round}: {result}");
        // Lane B468 (`landed`): read with the load's answer. That update's step jumps and resets
        // the event frame; only its end advances `updates`.
        let answered = state(g)["updates"].as_u64().unwrap();
        assert_eq!(unsafe { ffxu_save_book(g) }, book);
        if through_load_page {
            assert_eq!(unsafe { ffxu_close_save_screen(g) }, 1);
            wait_for(g, || unsafe { ffxu_save_screen(g) } == 0);
        }
        wait_to(g, &format!("round {round}: Besaid landed"), || {
            landed(&state(g), 0x46, answered, 30)
        });
    }
    // Lane B546 (save in a cutscene): developer save 6 opens on Besaid's arrival scene, which gives
    // no control for 45 s without a tap. The place allows a save there (code 7), the pack says it
    // was made in a scene, and loading it puts the party back at the room's entrance, where the
    // scene plays again from its first frames. A field save loaded over the scene ends it.
    {
        use crate::abi::saves::{ffxu_load_availability, ffxu_save_availability};
        let _ = text(g, ffxu_request_results);
        assert_eq!(unsafe { ffxu_request_devsave(g, 6) }, 1);
        // Asked without the answer: read after the request, plus one (lane B468).
        let asked = state(g)["updates"].as_u64().unwrap() + 1;
        wait_to(g, "developer save 6's scene allows a save", || {
            landed(&state(g), 70, asked, 0) && (unsafe { ffxu_save_availability(g) } == 7)
        });
        let scene = state(g);
        let story = scene["story"].as_u64().unwrap();
        eprintln!(
            "B546: Besaid's arrival scene at event frame {}: save {}, load {}, story {}",
            scene["event_frame"],
            unsafe { ffxu_save_availability(g) },
            unsafe { ffxu_load_availability(g) },
            story
        );
        assert_eq!(unsafe { ffxu_load_availability(g) }, 7, "a load from here leaves the scene (lane B148)");
        let mut cut = [0_u8; 0x6900];
        let mut cut_metadata = [0; 1024];
        assert_eq!(unsafe { ffxu_request_save_pack(g) }, 1);
        wait_to(g, "the scene's save pack", || {
            match unsafe {
                ffxu_take_save_pack(
                    g,
                    cut.as_mut_ptr(),
                    cut.len() as u32,
                    cut_metadata.as_mut_ptr(),
                    cut_metadata.len() as u32,
                )
            } {
                0 => false,
                1 => true,
                other => panic!(
                    "the scene did not pack a save: {other} ({})",
                    unsafe { CStr::from_ptr(cut_metadata.as_ptr()) }.to_string_lossy()
                ),
            }
        });
        let details: serde_json::Value =
            serde_json::from_slice(unsafe { CStr::from_ptr(cut_metadata.as_ptr()) }.to_bytes()).unwrap();
        assert_eq!(details["scene"], true, "the pack says it was made in a scene: {details}");
        assert_eq!(details["map"], 70, "{details}");
        assert_eq!(u16::from_le_bytes([cut[0xfa], cut[0xfb]]), 70);
        assert_eq!(
            u16::from_le_bytes([cut[0xf8], cut[0xf9]]),
            u16::from(cut[0x4c]),
            "the scene's save loads at the entrance the party came in by"
        );
        assert_eq!(unsafe { ffxu_request_load_pack(g, cut.as_ptr(), cut.len() as u32, 1) }, 1);
        wait_for(g, || {
            load_code = unsafe { ffxu_take_save_load(g, reply.as_mut_ptr(), reply.len() as u32) };
            load_code != 0
        });
        let result = unsafe { CStr::from_ptr(reply.as_ptr()) }.to_string_lossy();
        assert_eq!(load_code, 1, "{result}");
        let answered = state(g)["updates"].as_u64().unwrap();
        wait_to(g, "the scene's save landed in its room", || {
            landed(&state(g), 70, answered, 0)
        });
        let restart = state(g);
        eprintln!("B546: loaded at the room's entrance, event frame {}", restart["event_frame"]);
        assert!(
            restart["event_frame"].as_u64().is_some_and(|n| n < 90),
            "not mid-scene: the room's event started over ({restart})"
        );
        wait_to(g, "the arrival scene plays again from its entrance", || {
            (unsafe { ffxu_save_availability(g) } == 7)
        });
        assert_eq!(state(g)["story"], story, "the story the scene's save holds");
        let mut again = [0_u8; 0x6900];
        let mut again_metadata = [0; 1024];
        assert_eq!(unsafe { ffxu_request_save_pack(g) }, 1);
        wait_to(g, "a second pack in the restarted scene", || {
            match unsafe {
                ffxu_take_save_pack(
                    g,
                    again.as_mut_ptr(),
                    again.len() as u32,
                    again_metadata.as_mut_ptr(),
                    again_metadata.len() as u32,
                )
            } {
                0 => false,
                1 => true,
                other => panic!("the restarted scene did not pack a save: {other}"),
            }
        });
        // the restarted room holds what the scene's save holds: party and gil
        assert_eq!(&again[5..12], &cut[5..12], "party");
        assert_eq!(&again[0x14..0x18], &cut[0x14..0x18], "gil");
        eprintln!("B546: the restarted scene packs again, with the same party and gil");
        assert_eq!(
            unsafe { ffxu_request_load_pack(g, packed.as_ptr(), packed.len() as u32, 1) },
            1
        );
        wait_for(g, || {
            load_code = unsafe { ffxu_take_save_load(g, reply.as_mut_ptr(), reply.len() as u32) };
            load_code != 0
        });
        assert_eq!(load_code, 1);
        let answered = state(g)["updates"].as_u64().unwrap();
        wait_to(g, "the field save loaded over the scene", || {
            landed(&state(g), 0x46, answered, 30) && unsafe { ffxu_save_availability(g) } == 1
        });
    }
    // Lane R1: a fiend killed in a battle gives a death event (FFXU_TEST_BATTLE=1:
    // the fight takes about half a minute of taps on Enter).
    if std::env::var_os("FFXU_TEST_BATTLE").is_some() {
        assert_eq!(unsafe { ffxu_request_battle(g, 3, 0, 0) }, 1);
        let mut death = Vec::new();
        let (start, mut tap, mut taps) = (Instant::now(), Instant::now(), 0u32);
        while death.is_empty() && start.elapsed() < Duration::from_secs(100) {
            assert_eq!(unsafe { ffxu_is_running(g) }, 1, "{}", text(g, ffxu_state));
            if start.elapsed() > Duration::from_secs(6)
                && tap.elapsed() > Duration::from_millis(550)
            {
                // the game's own boosters: F2 the power-up, F4 the auto-battle, once each;
                // then Enter for whatever still waits
                tap = Instant::now();
                taps += 1;
                let key = match taps {
                    1 => 0x3c,
                    2 => 0x3e,
                    _ => 0x1c,
                };
                unsafe { ffxu_scan_input(g, key, 1) };
                sleep(Duration::from_millis(100));
                unsafe { ffxu_scan_input(g, key, 0) };
            }
            let mut held = Buf::default();
            if unsafe { crate::abi::fx_events(g, &mut held) } == 1 {
                let bytes = unsafe { slice::from_raw_parts(held.ptr, held.len as usize) };
                for e in bytes.as_chunks::<48>().0 {
                    if u32::from_le_bytes(e[..4].try_into().unwrap()) == 2 {
                        death = e.to_vec();
                    }
                }
            }
            sleep(Duration::from_millis(15));
        }
        assert!(!death.is_empty(), "no death event: {}", text(g, ffxu_state));
        let word = |i: usize| u32::from_le_bytes(death[4 * i..4 * i + 4].try_into().unwrap());
        eprintln!(
            "death: slot {} id {:#x} actor {:#x} kind {} effect {:#x} serial {} after {:.0?}",
            word(2) as i32,
            word(3),
            word(4),
            word(5),
            word(6),
            word(11),
            start.elapsed()
        );
        assert!((0x14..=0x1b).contains(&word(4)) && (word(2) as i32) >= 0);
        assert_eq!(word(6) & 0xff, word(4));
        sleep(Duration::from_secs(4));
    }
    // Lane B66: map-jump pre-check and live jump from Besaid beach (70) to Besaid village (17, bsvr00).
    {
        wait_for(g, || unsafe { ffxu_save_availability(g) } == 1);
        let check_jump = |map: i32, entrance: i32| -> String {
            let mut buf = [0 as c_char; 512];
            let n = unsafe { ffxu_map_jump_check(g, map, entrance, buf.as_mut_ptr(), 512) };
            assert!((0..512).contains(&n), "map_jump_check({map}, {entrance}) -> {n}");
            unsafe { CStr::from_ptr(buf.as_ptr()) }
                .to_string_lossy()
                .into_owned()
        };
        let why3 = check_jump(3, 0);
        assert!(why3.contains("crashes"), "room 3 refusal: {why3}");
        assert_eq!(unsafe { ffxu_request_map_jump(g, 3, 0) }, 0);
        assert!(text(g, ffxu_last_error).contains("crashes"));
        let why186 = check_jump(186, 0);
        assert!(why186.contains("hangs"), "room 186 refusal: {why186}");
        let why399 = check_jump(399, 0);
        assert!(why399.contains("soft reset"), "room 399 refusal: {why399}");
        // The gate is read only while asked (lane B66 review): the first ask may answer "checking".
        let mut ok17 = check_jump(17, 0);
        wait_for(g, || {
            ok17 = check_jump(17, 0);
            ok17.is_empty()
        });
        assert!(ok17.is_empty(), "expected room 17 allowed from Besaid beach, got: {ok17}");
        let _ = text(g, ffxu_request_results);
        assert_eq!(unsafe { ffxu_request_map_jump(g, 17, 0) }, 1);
        let mut jump_reply = String::new();
        wait_for(g, || {
            jump_reply = text(g, ffxu_request_results);
            jump_reply.contains("map jump queued") || jump_reply.contains("err ")
        });
        eprintln!("B66 map jump 70 -> 17: {jump_reply}");
        assert!(jump_reply.contains("map jump queued: room 17"), "{jump_reply}");
        // Lane B468 (`landed`): read with the reply. The update that queued the jump is the one
        // whose step lands in room 17; only its end advances `updates`.
        let answered = state(g)["updates"].as_u64().unwrap();
        wait_to(g, "room 17 landed", || landed(&state(g), 17, answered, 15));
        eprintln!("B66 arrived at room 17 (bsvr00)");
    }
    assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
    wait_for(g, parked);
    let stopping = Instant::now();
    assert_eq!(unsafe { ffxu_stop(g, 10.0) }, 1);
    assert!(stopping.elapsed() < Duration::from_millis(2200));
    std::mem::forget(guard);
    std::fs::remove_dir_all(docs).unwrap();
}

