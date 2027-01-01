// SPDX-License-Identifier: MIT OR Apache-2.0
// Adapted from gd-ffx; see THIRD-PARTY-NOTICES.md.

//! Game lifecycle and frame-boundary requests. Only the owner thread accesses Game.
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Condvar, Mutex, OnceLock, Weak};
use std::thread::{self, JoinHandle};
use std::time::{Duration, Instant};

use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next, Shared, Stop};
use ffx_host::requests::Request;
use ffx_host::table::{Args, Link, Ret};
use serde_json::{Value, json};

use crate::platform::{Bridge, UnityPlatform};
use crate::snapshots::Encoded;

pub(crate) static BRIDGE: OnceLock<Arc<Bridge>> = OnceLock::new();

/// Lane B310: defaults false (fail-closed). Development Unity builds enable it
/// via `ffxu_enable_dev_battle_win` right before `ffxu_start`; `Game::start`
/// takes it (one-shot: it reads and clears it), so an enable is spent by the
/// start that follows it and never carries over to a later start.
static DEV_BATTLE_WIN: AtomicBool = AtomicBool::new(false);

pub(crate) fn enable_dev_battle_win() {
    DEV_BATTLE_WIN.store(true, Ordering::SeqCst);
}

/// Reads and clears the development battle-win permission (review B310).
fn take_dev_battle_win() -> bool {
    DEV_BATTLE_WIN.swap(false, Ordering::SeqCst)
}

/// Lane B530: defaults false (fail-closed), exactly as DEV_BATTLE_WIN. Dev Unity builds
/// enable Lua eval via `ffxu_enable_dev_eval` right before `ffxu_start`; `Game::start`
/// takes it (one-shot), so an enable is spent by the start that follows it. Without it
/// every eval memory read/write is refused.
static DEV_EVAL: AtomicBool = AtomicBool::new(false);

pub(crate) fn enable_dev_eval() {
    DEV_EVAL.store(true, Ordering::SeqCst);
}

/// Reads and clears the Lua-eval permission (lane B530).
fn take_dev_eval() -> bool {
    DEV_EVAL.swap(false, Ordering::SeqCst)
}

/// Largest one eval read/write may touch (lane B530): the C# side caps at the same.
pub(crate) const EVAL_MAX_BYTES: usize = 4096;

/// Whether an eval address may be read/written (lane B530): the host image range,
/// rebased from its `ffx.sym` address. Outside it is refused rather than read.
pub(crate) fn eval_rebase(addr: u32) -> Option<u32> {
    // Every guest address is IMAGE_BASE-relative upward (image, heap and
    // stacks alike); below the image base is never a game address.
    (addr >= ffx_bridge::IMAGE_BASE).then_some(addr)
}

/// Lane B530: the outcomes of eval writes. Only `ffxu_eval_write_result` takes them, never the shared results
/// queue, whose answers belong to the request that asked for them (lane B456's rule).
static EVAL_WRITE_OUTCOMES: std::sync::Mutex<std::collections::VecDeque<String>> =
    std::sync::Mutex::new(std::collections::VecDeque::new());

/// Reads `len` bytes of game memory for Lua eval (lane B530), through the host arena
/// (the same `ffx_bridge::Mem` path every port reads through). Whole or not at all: a
/// range that is not mapped is refused (the arena would answer zeros), so a caller never
/// takes zeros for missing bytes. Fail-closed unless dev eval was enabled at start.
pub(crate) fn eval_read(
    shared: &Shared,
    dev_eval: bool,
    addr: u32,
    out: &mut [u8],
) -> Result<usize, String> {
    eval_read_arena(shared.arena(), dev_eval, addr, out)
}

/// [`eval_read`] on an arena (the unit tests' entry).
pub(crate) fn eval_read_arena(
    arena: &ffx_host::arena::Arena,
    dev_eval: bool,
    addr: u32,
    out: &mut [u8],
) -> Result<usize, String> {
    if !dev_eval {
        return Err("eval memory refused: development builds only (no --lua-eval)".into());
    }
    if out.len() > EVAL_MAX_BYTES {
        return Err("eval memory refused: length over 4096".into());
    }
    let Some(addr) = eval_rebase(addr) else {
        return Err("eval memory refused: address outside the game image".into());
    };
    if !arena.is_mapped(addr, out.len()) {
        return Err(format!(
            "eval memory refused: {} bytes at 0x{addr:08x} are not mapped (nothing read)",
            out.len()
        ));
    }
    arena.read_bytes(addr, out);
    Ok(out.len())
}

/// Writes `data` at `addr` for Lua eval (lane B530), on the game thread where it is at a frame
/// boundary (a park job: [`Game::enqueue_park_job`]). Whole or not at all: an unmapped range is
/// refused (the arena would drop the write silently). The line is the write's record, old and new
/// bytes; a refusal starts with "eval write refused".
pub(crate) fn eval_write_arena(
    arena: &ffx_host::arena::Arena,
    dev_eval: bool,
    addr: u32,
    data: &[u8],
) -> Result<String, String> {
    if !dev_eval {
        return Err("eval write refused: development builds only (no --lua-eval)".into());
    }
    if data.is_empty() || data.len() > EVAL_MAX_BYTES {
        return Err("eval write refused: the length must be 1 to 4096".into());
    }
    let Some(addr) = eval_rebase(addr) else {
        return Err("eval write refused: address outside the game image".into());
    };
    if !arena.is_mapped(addr, data.len()) {
        return Err(format!(
            "eval write refused: {} bytes at 0x{addr:08x} are not mapped (nothing written)",
            data.len()
        ));
    }
    let mut old = vec![0u8; data.len()];
    arena.read_bytes(addr, &mut old);
    arena.write_bytes(addr, data);
    Ok(format!(
        "eval write: {} bytes @0x{addr:08x} old={} new={}",
        data.len(),
        eval_hex(&old),
        eval_hex(data)
    ))
}

/// The first [`EVAL_HEX_SHOWN`] bytes in hex, then how many more there are: a 4096-byte
/// write is one line of log, not 16 KB of it.
fn eval_hex(bytes: &[u8]) -> String {
    let shown = &bytes[..bytes.len().min(EVAL_HEX_SHOWN)];
    let mut hex: String = shown.iter().map(|b| format!("{b:02x}")).collect();
    if bytes.len() > EVAL_HEX_SHOWN {
        hex.push_str(&format!("..({} more)", bytes.len() - EVAL_HEX_SHOWN));
    }
    hex
}

const EVAL_HEX_SHOWN: usize = 64;

/// The front of `pending`, taken only when `cap` bytes hold it whole (`write_text` needs one
/// more than the text for its terminator); otherwise a copy, and it stays for the next ask.
pub(crate) fn take_if_fits(pending: &mut std::collections::VecDeque<String>, cap: usize) -> String {
    match pending.front() {
        None => String::new(),
        Some(line) if cap > line.len() => pending.pop_front().unwrap_or_default(),
        Some(line) => line.clone(),
    }
}

enum Job {
    Party([u8; 8]),
    Request(Request),
    /// The self-check's full Overdrive gauge for this actor, at the battle's
    /// first turn menu (`crate::battle::fill_gauge_for_self_check`).
    FullGauge(u32, u32),
    /// Self-check only: unlocks all four of Wakka's Slots commands
    /// (`0x3074..=0x3077`) in `g_SaveData` (`crate::overdrive::unlock_wakka_reels_for_self_check`).
    UnlockWakkaReels,
    /// Developer shortcut (lane B92): ends the active battle as a win through
    /// the game's own end-of-battle path (`crate::battle::win_battle`).
    WinBattle,
    /// Lane B565: end the active battle as the party falling (`crate::battle::lose_battle`).
    /// Queued only when `--selftest-wipe` is set.
    LoseBattle,
    /// Lane B148: end the battle as an escape before a load.
    LeaveBattle,
    /// Lane B178 (self-checks only): Firestrike on these characters' weapons
    /// (`crate::battle::give_firestrike_for_self_check`), before a battle.
    Firestrike(Vec<u32>),
    /// Lane B289 (self-checks only): seed Monster Arena unlock flags & captures
    /// (`crate::arena_captures::seed_for_self_check`).
    SeedArena(bool),
    /// Lane B291 (self-checks only): Capture on these characters' weapons
    /// (`crate::battle::give_capture_for_self_check`), before a battle.
    Capture(Vec<u32>),
    /// Lane B383 (self-checks only): sets `SAVE_MENU` bit `0x800` (Config -> Aeons -> Normal)
    /// so developer saves play full summon animations (`crate::battle::enable_full_summons_for_self_check`).
    FullSummons,
}

impl Job {
    /// Lane B601: whether it changes the save block (`g_SaveData`): refused while that is another player's, when it is
    /// asked for and again when it is served. No wildcard, so that a new job has to say. A developer save replaces
    /// the whole block and ends the borrow instead (`crate::save_borrow::replaced`).
    fn writes_save(&self) -> bool {
        match self {
            Self::Party(_)
            | Self::UnlockWakkaReels
            | Self::Firestrike(_)
            | Self::SeedArena(_)
            | Self::Capture(_)
            | Self::FullSummons => true,
            Self::Request(_) | Self::FullGauge(..) | Self::WinBattle | Self::LoseBattle | Self::LeaveBattle => false,
        }
    }

    fn refused(&self) -> bool {
        self.writes_save() && crate::save_borrow::refuses(crate::save_borrow::Writer::GameEdit)
    }
}

type Inbox = Arc<Mutex<Vec<Job>>>;
type Results = Arc<Mutex<Vec<String>>>;

type BoundaryJob = Box<dyn FnOnce(&mut Exec) -> Result<String, String> + Send>;
/// Lane B545: a job that needs only the game's memory and a game thread that is at a frame
/// boundary about to park (a Lua-eval write while paused). It gets the shared host state, as
/// `Game::with_parked_boundary` gives one.
type ParkJob = Box<dyn FnOnce(&Shared) -> Result<String, String> + Send>;

#[derive(Default)]
struct ParkState {
    requested: bool,
    parked: bool,
    stopping: bool,
    steps: u32,
    pending: Vec<BoundaryJob>,
    ready: Vec<BoundaryJob>,
    /// Lane B545: jobs for the parked frame. The game thread runs them where it parks, so none
    /// of them gets an update of its own; one that never gets its park (the pause ended first, or
    /// a step was asked) runs in the update that follows, like any boundary job.
    at_park: Vec<ParkJob>,
}

#[derive(Default)]
struct Boundary {
    state: Mutex<ParkState>,
    wake: Condvar,
}

// The core runs once per process; install the executor hook's context once.
static FRAME_JOBS: OnceLock<(Arc<Boundary>, Results)> = OnceLock::new();

impl ParkState {
    /// Lane B545: whether the game thread's next boundary is a park with nothing to run (no
    /// step asked), so a job for the parked frame gets its park there. A boundary job waiting
    /// makes that boundary run an update instead, which then runs the park job too.
    fn parks_next(state: &ParkState) -> bool {
        state.requested && !state.stopping && state.steps == 0
    }
}

impl Boundary {
    fn state(&self) -> std::sync::MutexGuard<'_, ParkState> {
        self.state
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
    }

    fn stop(&self) {
        let mut state = self.state();
        state.stopping = true;
        self.wake.notify_all();
    }

    fn wait_at_frame(&self, shared: &Shared) {
        let mut state = self.state();
        let mut held_at = None;
        let mut wall_hold = None;
        let mut pause_wall_start = None;
        // lane B611: the other games of a shared battle would wait with this one
        while state.requested
            && !state.stopping
            && state.steps == 0
            && state.pending.is_empty()
            && !crate::battle_sync::enforced()
        {
            // Lane B545: a job for the parked frame runs on it, here where the game thread is at
            // its boundary (the boundary lock is held, as for `Game::with_parked_boundary`): before
            // the thread parks, or right after a wake. Then the thread goes on parking.
            if !state.at_park.is_empty() {
                let jobs = std::mem::take(&mut state.at_park);
                run_park_jobs(shared, jobs);
                continue;
            }
            state.parked = true;
            held_at.get_or_insert_with(|| shared.clock.now());
            pause_wall_start.get_or_insert_with(Instant::now);
            if shared.clock.is_real() {
                wall_hold.get_or_insert_with(crate::input_timing::begin_wall_hold);
            }
            // Host-level cancellation can happen without going through Game::stop.
            state = self
                .wake
                .wait_timeout(state, Duration::from_millis(100))
                .unwrap_or_else(std::sync::PoisonError::into_inner)
                .0;
            if shared.sync.stopping() {
                state.stopping = true;
            }
        }
        state.parked = false;
        drop(wall_hold);
        if let Some(started) = pause_wall_start {
            #[allow(clippy::cast_possible_truncation)]
            crate::host_cost::note_pause_hold(started.elapsed().as_nanos() as u64);
        }
        if !state.stopping {
            // A job batch gets one update of its own only if no explicit step
            // already permits this update. Jobs arriving later wait for the next boundary.
            state.steps = state.steps.saturating_sub(1);
            let mut pending = std::mem::take(&mut state.pending);
            state.ready.append(&mut pending);
            // Lane B545: what waited for a park that did not come (the pause ended, a step was
            // asked, another boundary job's update runs) is that update's job now.
            let mut left = std::mem::take(&mut state.at_park);
            for job in left.drain(..) {
                state.ready.push(Box::new(move |exec| job(exec.shared())));
            }
            if let Some(since) = held_at.filter(|_| shared.clock.is_real()) {
                discount_hold(shared, shared.clock.now() - since);
            }
        }
    }
}

/// Keeps a hold of `held` seconds (real clock) out of the game's pacing, so
/// the updates after it run as if it never happened: no catch-up.
/// `Game_Main`'s limiter (`g_FrameLimiterLast`, from `g_AppStartTime`) would
/// otherwise run its frames back to back, and `PApplication::frame` would
/// give the next update the whole hold as its step (`app +0x24`, the `dt`
/// `Sg_FrameSync` turns into up to 9 world ticks). The step is the app's
/// time less its paused time (`app +0x28`, `f32`), which is where the game
/// keeps its own holds; the absolute clocks (`GetTime`, `g_AppStartTime`,
/// `graphicGetTimeInMicroseconds`) are left alone, so FMOD and the loader,
/// which run on during the hold, never see time go back.
///
/// App time (`getAppTime`, `graphicGetTime`) does step back by the hold. Its
/// one reader off the main thread is the vsync thread's play-time count
/// (`Atel_PlayTimeUpdate_0086ca20`), which counts the hold as it happens and
/// would then wait until app time passed its stamp again: its stamp
/// (`g_AtelPlayTimeLast`) steps back too, so a park counts as play time and
/// the count goes on at once, as after the original's Esc menu.
fn discount_hold(shared: &Shared, held: f64) {
    const LIMITER_LAST: u32 = 0x00cc_9d00;
    const APP_PAUSED: u32 = 0x28;
    const PLAY_TIME_LAST: u32 = 0x0132_5b84;
    let mut mem = ffx_host::arena::ArenaMem {
        arena: Arc::clone(shared.arena()),
    };
    let last: f64 = mem.read(LIMITER_LAST);
    mem.write(LIMITER_LAST, last + held);
    let app = shared.clock.app.load(std::sync::atomic::Ordering::Acquire);
    if app != 0 {
        let paused: f32 = mem.read(app + APP_PAUSED);
        #[allow(clippy::cast_possible_truncation)] // the game's own f32s
        {
            mem.write(app + APP_PAUSED, (f64::from(paused) + held) as f32);
            let stamp: f32 = mem.read(PLAY_TIME_LAST);
            mem.write(PLAY_TIME_LAST, (f64::from(stamp) - held) as f32);
        }
    }
}

/// Whether the game is parked at its frame boundary (FFXU's pause, the Esc menu): the movie's read hook stops feeding
/// its sound then, since the FMOD thread that reads it is not parked (B18).
pub(crate) fn parked() -> bool {
    FRAME_JOBS.get().is_some_and(|(b, _)| {
        let s = b.state();
        s.parked && s.requested
    })
}

/// Requests a frame-boundary pause from a native debugger hit (lane B73): clears any remaining
/// step count so `Boundary::wait_at_frame` parks immediately at the boundary that just ran.
pub(crate) fn request_break_pause() {
    if let Some((boundary, _)) = FRAME_JOBS.get() {
        let mut s = boundary.state();
        s.requested = true;
        s.steps = 0;
    }
}

/// Lane B545: runs jobs for the parked frame on the game thread (called with the boundary lock
/// held, from [`Boundary::wait_at_frame`]). Their outcomes go where a boundary job's go.
fn run_park_jobs(shared: &Shared, jobs: Vec<ParkJob>) {
    let Some((_, results)) = FRAME_JOBS.get() else {
        return;
    };
    for job in jobs {
        let outcome = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| job(shared)))
            .unwrap_or_else(|_| Err("park job panicked".into()));
        report_job(outcome, results);
    }
}

/// A job's outcome as the frontend reads it: it knows a refusal by its "err " (`RequestAnswers.IsRefusal`), which is
/// added here and nowhere else.
fn answer(outcome: Result<String, String>) -> String {
    outcome.unwrap_or_else(|e| format!("err {e}"))
}

/// A job's outcome for the shared results queue; a panicking job is contained on the game thread.
fn report_job(outcome: Result<String, String>, results: &Results) {
    let line = answer(outcome);
    // lane B530: a job that answers Ok("") reported its own outcome elsewhere
    if line.is_empty() {
        return;
    }
    if let Ok(mut results) = results.lock() {
        results.push(line);
    }
}

/// [`report_job`], and in the log too.
fn report_and_log(outcome: Result<String, String>, results: &Results) {
    let line = answer(outcome);
    eprintln!("ffx: {line}");
    if let Ok(mut results) = results.lock() {
        results.push(line);
    }
}

// TrophyGetError is the first unconditional call inside the original animate
// body, after the host has published the snapshot, parked and serviced requests.
fn run_frame_jobs(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if exec.is_main()
        && let Some((boundary, results)) = FRAME_JOBS.get()
    {
        let jobs = {
            let mut state = boundary.state();
            if state.stopping {
                Vec::new()
            } else {
                std::mem::take(&mut state.ready)
            }
        };
        // lane B490: a developer save copied in at this frame's boundary gets the sphere grid's totals rebuilt
        // first, before any other observer reads the records
        if let Some(line) = crate::devboot::observe(exec) {
            eprintln!("ffx: {line}");
            if let Ok(mut results) = results.lock() {
                results.push(line);
            }
        }
        crate::abi::saves::observe(exec);
        crate::abi::pause::observe(exec);
        crate::abi::name_entry::observe(exec);
        crate::map_jump::observe(exec);
        crate::ability_curator::observe(exec); // lane B431: clear again what the game gave back
        for job in jobs {
            let outcome = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| job(exec)))
                .unwrap_or_else(|_| Err("boundary job panicked".into()));
            report_job(outcome, results);
        }
        crate::cloister::observe(exec);
        crate::heading::observe(exec);
        crate::battle_cameras::observe(exec); // lane B52
        crate::scene_actors::observe(exec); // lane mp-scene-actors: what is released goes back in a menu too
    }
    next.call(exec, args)
}

pub(crate) struct Game {
    pub(crate) bridge: Arc<Bridge>,
    pub(crate) error: String,
    pub(crate) held: Vec<u8>,
    /// Lane B19: `ffxu_texture_animations`' result (asked for every update,
    /// so it keeps its own storage).
    pub(crate) texanim: Vec<u8>,
    /// Lane B324: `ffxu_char_texture_animations`' result (per-character overlay layers).
    pub(crate) char_texanim: Vec<u8>,
    /// Lane B164: `ffxu_layer_states`' result (2D layer alpha, offset/scale, UI prerender flags).
    pub(crate) layer_state: Vec<u8>,
    /// Lane B23: `ffxu_dream_filter`'s result (its own storage, as `texanim`).
    pub(crate) dream: Vec<u8>,
    /// Lane B23: `ffxu_battle_shatter`'s result.
    pub(crate) shatter: Vec<u8>,
    /// Lane B512: `ffxu_battle_entry`'s result.
    pub(crate) entry: Vec<u8>,
    /// Lane B22: `ffxu_hidden_parts`' result (asked for every frame).
    pub(crate) parts: Vec<u8>,
    /// Lane B181: `ffxu_vfx_actor_draws`' result (VFX-drawn / mesh-alpha characters).
    pub(crate) vfx_actors: Vec<u8>,
    /// Lane B419: `ffxu_mesh_matrices`' result (off-world character slots and `graphicAddMeshMatrix` draws).
    pub(crate) mesh_matrices: Vec<u8>,
    /// Lane B193: `ffxu_actor_hsv`'s result (per-character HSV pass and stone status).
    pub(crate) actor_hsv: Vec<u8>,
    /// Lane B68: `ffxu_atel_workers`' held binary buffer (only filled while Atel view is open).
    pub(crate) atel_workers: Vec<u8>,
    /// Lane B102: `ffxu_shop_state`'s held binary buffer (only filled while a shop is open).
    pub(crate) shop: Vec<u8>,
    /// Lane B289: `ffxu_arena_state`'s held binary buffer (only filled while slot 0xb is open).
    pub(crate) arena: Vec<u8>,
    pub(crate) equipment: Vec<u8>,
    /// Lane B371 (map-fog): cached guide fog bitmap and generation counter.
    pub(crate) map_fog: crate::abi::map::MapFogCache,
    /// Lane B151: `ffxu_items_state`'s held binary buffer (only filled while Items is open).
    pub(crate) items: Vec<u8>,
    /// Lane B162: `ffxu_status_state` and `ffxu_overdrive_menu_state` held buffers.
    pub(crate) status_page: Vec<u8>,
    pub(crate) overdrive_menu: Vec<u8>,
    /// Lane B421: `ffxu_mix_table`, `ffxu_mix_events` and `ffxu_mix_inventory` held buffers.
    pub(crate) mix_table: Vec<u8>,
    pub(crate) mix_events: Vec<u8>,
    pub(crate) mix_inventory: Vec<u8>,
    pub(crate) fx: Vec<u8>,
    pub(crate) fx_topologies: Arc<[u8]>,
    pub(crate) cloth: Vec<u8>,
    pub(crate) snapshots: Option<Encoded>,
    pub(crate) results: Results,
    shared: Arc<Mutex<Option<Arc<Shared>>>>,
    inbox: Inbox,
    boundary: Arc<Boundary>,
    boot_speed: Arc<Mutex<f64>>,
    outcome: Arc<Mutex<Option<String>>>,
    thread: Option<JoinHandle<()>>,
    started: Instant,
    dev_battle_win: bool,
    dev_eval: bool,
}

fn prepare_documents(game_dir: &Path, documents: &Path) -> Result<PathBuf, String> {
    // Resolve existing ancestors before creating directories, including symlinks.
    if !documents.is_absolute() {
        return Err("documents folder must be absolute".into());
    }
    let absolute = documents;
    if absolute
        .components()
        .any(|c| c == std::path::Component::ParentDir)
    {
        return Err("documents folder must not contain '..'".into());
    }
    let ancestor = absolute
        .ancestors()
        .find(|p| p.exists())
        .ok_or("documents path has no existing ancestor")?;
    let resolved = ancestor
        .canonicalize()
        .map_err(|e| e.to_string())?
        .join(absolute.strip_prefix(ancestor).map_err(|e| e.to_string())?);
    if resolved.starts_with(game_dir)
        || game_dir.starts_with(&resolved)
        || resolved.components().any(|c| {
            c.as_os_str().eq_ignore_ascii_case("steamapps")
                || c.as_os_str().eq_ignore_ascii_case("compatdata")
                || c.as_os_str().eq_ignore_ascii_case("userdata")
        })
    {
        return Err("documents must be isolated from the game folder and Steam library".into());
    }
    std::fs::create_dir_all(&resolved).map_err(|e| format!("documents folder: {e}"))?;
    let marker = resolved.join(".ffxu-sandbox");
    const MAGIC: &[u8] = b"FFX Unity private documents v1\n";
    match std::fs::symlink_metadata(&marker) {
        Ok(meta)
            if meta.file_type().is_file()
                && meta.len() == MAGIC.len() as u64
                && std::fs::read(&marker).is_ok_and(|bytes| bytes == MAGIC) => {}
        Ok(_) => return Err("documents sandbox marker is invalid".into()),
        Err(e) if e.kind() == std::io::ErrorKind::NotFound => {
            if std::fs::read_dir(&resolved)
                .map_err(|e| e.to_string())?
                .next()
                .is_some()
            {
                return Err(
                    "pass a new or empty private documents folder, not an existing save folder"
                        .into(),
                );
            }
            use std::io::Write as _;
            std::fs::File::create_new(&marker)
                .and_then(|mut f| f.write_all(MAGIC))
                .map_err(|e| format!("documents sandbox marker: {e}"))?;
        }
        Err(e) => return Err(format!("documents sandbox marker: {e}")),
    }
    Ok(resolved)
}

impl Game {
    pub(crate) fn start(game_dir: &str, documents: &str) -> Result<Self, String> {
        if BRIDGE.get().is_some() {
            return Err("the game core was already started in this process".into());
        }
        if game_dir.is_empty() || documents.is_empty() {
            return Err("the game and documents directories must be specified".into());
        }
        let game_dir = Path::new(game_dir)
            .canonicalize()
            .map_err(|e| format!("game folder: {e}"))?;
        let exe = game_dir.join("FFX.exe");
        if !exe.is_file() {
            return Err("no FFX.exe in the game folder".into());
        }
        let resolved = prepare_documents(&game_dir, Path::new(documents))?;
        let bridge = Arc::new(Bridge::default());
        // The host owns process-lifetime state and has no uninstall/reset operation.
        ffx_host::platform::install(Box::new(
            UnityPlatform::new(Arc::clone(&bridge)).with_documents(resolved.clone()),
        ))
        .map_err(|_| "another native platform is already installed")?;
        let _ = BRIDGE.set(Arc::clone(&bridge));
        // lane B470: the player's levels set before the bridge was there reach FFXU's own mix too
        for (k, level) in crate::media::levels().iter().enumerate() {
            if let Some(v) = *level {
                bridge.audio.set_level(k, v);
            }
        }
        let shared = Arc::new(Mutex::new(None));
        let outcome = Arc::new(Mutex::new(None));
        let (shared_thread, outcome_thread, bridge_thread) = (
            Arc::clone(&shared),
            Arc::clone(&outcome),
            Arc::clone(&bridge),
        );
        let boot_speed = Arc::new(Mutex::new(1.0));
        let speed_thread = Arc::clone(&boot_speed);
        let inbox: Inbox = Arc::default();
        let results = Arc::new(Mutex::new(Vec::new()));
        let boundary = Arc::new(Boundary::default());
        let _ = FRAME_JOBS.set((Arc::clone(&boundary), Arc::clone(&results)));
        let boundary_thread = Arc::clone(&boundary);
        let native_opening = crate::abi::native_opening();
        let dev_battle_win = take_dev_battle_win();
        let dispatcher = (Arc::clone(&inbox), Arc::clone(&results), dev_battle_win);
        let thread = thread::Builder::new()
            .name("ffx-game".into())
            .stack_size(64 << 20)
            .spawn(move || {
                let result = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
                    run_game(
                        exe,
                        resolved,
                        native_opening,
                        &shared_thread,
                        &speed_thread,
                        dispatcher,
                        boundary_thread,
                    )
                }))
                .unwrap_or_else(|_| "error: the game thread panicked".into());
                if let Some(s) = shared_thread.lock().ok().and_then(|s| s.clone()) {
                    s.stop_all(Stop::Milestone("the game's main thread ended".into()));
                    while s.running_threads() != 0 {
                        thread::sleep(Duration::from_millis(5));
                    }
                }
                bridge_thread.audio.stop();
                // the player's log keeps stderr: say why the game ended, with
                // the host's last notes (a main thread's failure and its
                // return addresses are only noted, not printed)
                eprintln!("{}", ended_report(&result, &ffx_host::log::notes()));
                if let Ok(mut o) = outcome_thread.lock() {
                    *o = Some(result);
                }
            })
            .map_err(|e| format!("game thread: {e}"))?;
        Ok(Self {
            bridge,
            shared,
            outcome,
            thread: Some(thread),
            started: Instant::now(),
            boot_speed,
            error: String::new(),
            held: Vec::new(),
            texanim: Vec::new(),
            char_texanim: Vec::new(),
            layer_state: Vec::new(),
            dream: Vec::new(),
            shatter: Vec::new(),
            entry: Vec::new(),
            parts: Vec::new(),
            vfx_actors: Vec::new(),
            mesh_matrices: Vec::new(),
            actor_hsv: Vec::new(),
            atel_workers: Vec::new(),
            shop: Vec::new(),
            arena: Vec::new(),
            equipment: Vec::new(),
            map_fog: crate::abi::map::MapFogCache::default(),
            items: Vec::new(),
            status_page: Vec::new(),
            overdrive_menu: Vec::new(),
            mix_table: Vec::new(),
            mix_events: Vec::new(),
            mix_inventory: Vec::new(),
            fx: Vec::new(),
            fx_topologies: Arc::default(),
            cloth: Vec::new(),
            snapshots: None,
            inbox,
            boundary,
            results,
            dev_battle_win,
            dev_eval: take_dev_eval(),
        })
    }

    pub(crate) fn shared(&self) -> Option<Arc<Shared>> {
        self.shared.lock().ok().and_then(|s| s.clone())
    }

    pub(crate) fn sample(&self) {
        if let Some(s) = self.shared() {
            crate::flash::sample(&s.iggy);
        }
    }

    pub(crate) fn running(&self) -> bool {
        self.thread.as_ref().is_some_and(|t| !t.is_finished())
    }

    pub(crate) fn stop(&mut self, seconds: f64) -> bool {
        let Some(t) = &self.thread else { return true };
        let seconds = if seconds.is_nan() {
            0.0
        } else {
            seconds.clamp(0.0, 2.0)
        };
        let limit = Duration::from_secs_f64(seconds);
        let start = Instant::now();
        crate::hidden::set_hidden(false);
        self.bridge.close();
        self.boundary.stop();
        self.bridge.audio.stop();
        let mut asked = false;
        while !t.is_finished() {
            let elapsed = start.elapsed();
            if !asked
                && elapsed >= limit / 2
                && let Some(s) = self.shared()
            {
                s.stop_all(Stop::Milestone("stopped by the Unity frontend".into()));
                asked = true;
            }
            if elapsed >= limit {
                crate::load_stalls::report_at_quit();
                crate::hook_census::report_at_quit();
                return false;
            }
            thread::sleep(Duration::from_millis(5).min(limit.saturating_sub(elapsed)));
        }
        if let Some(t) = self.thread.take() {
            let _ = t.join();
        }
        let shared_before_stop = self.shared();
        crate::atel_breaks::reset(shared_before_stop.as_ref());
        crate::abi::name_entry::reset();
        crate::cloister::reset();
        crate::map_jump::reset();
        crate::msg_skip::reset();
        crate::orbit_camera::reset();
        crate::cutscene_skip::reset();
        crate::hidden::reset();
        crate::vfx_cull::reset();
        crate::rwtt::reset();
        crate::shop::reset();
        crate::arena::reset();
        crate::arena_captures::reset();
        crate::formation::reset();
        crate::blitz::reset();
        crate::blitz_techcopy::reset();
        crate::equipment::reset();
        crate::equipment_table::reset();
        crate::spoil_gear::reset();
        crate::party_picker::reset();
        crate::items::reset();
        crate::abilities::reset();
        crate::extra_menus::reset();
        crate::cursor_sound::reset();
        crate::overdrive_sync::reset();
        crate::menu_select::reset();
        crate::status_overdrive::reset();
        crate::mix::reset();
        crate::save_borrow::stopped(shared_before_stop.as_ref().map(|s| &**s.arena())); // lane B601: only once the game's thread is gone
        crate::battle_sync::reset();
        crate::encounter_gate::reset();
        crate::scene_actors::DESK.reset(); // lane mp-scene-actors
        crate::host_cost::set_telemetry_enabled(false);
        true
    }

    pub(crate) fn last_error(&self) -> String {
        let outcome = self.outcome.lock().ok().and_then(|s| s.clone());
        last_error_of(&self.error, outcome.as_deref())
    }

    pub(crate) fn fail(&mut self, message: &str) -> bool {
        self.error = message.into();
        false
    }

    pub(crate) fn state(&self) -> Value {
        let shared = self.shared();
        let a = self.bridge.audio.stats();
        let st = self.bridge.audio.stretch_stats();
        let (queued_ms, mean_ms) = crate::audio::latency(a.queued, a.mean_queued);
        let mut d = json!({
            "running": self.running(), "booted": shared.is_some(), "error": self.last_error(),
            "outcome": self.outcome.lock().ok().and_then(|s| s.clone()).unwrap_or_default(),
            "seconds": self.started.elapsed().as_secs_f64(), "focused": self.bridge.focused(),
            "audio_running": a.running, "audio_queued": a.queued, "audio_underruns": a.underruns,
            "audio_mean_queued": a.mean_queued, "audio_pulled": a.pulled, "audio_dropped": a.dropped,
            "audio_queued_ms": queued_ms, "audio_mean_queued_ms": mean_ms,
            "audio_output_latency_ms": 0.0, "audio_latency_ms": mean_ms,
            "audio_stretch_rate": st.rate, "audio_stretch_blocks": st.blocks, "audio_stretch_mean_us": st.mean_us, "audio_stretch_worst_us": st.worst_us, "audio_stretch_ms": 1000.0 * st.delay, "audio_stretch_max_ms": 1000.0 * st.latency as f64 / f64::from(crate::platform::AUDIO_RATE),
            "audio_stretch_in": st.frames_in, "audio_stretch_out": st.frames_out, "audio_stretch_held": st.held, "audio_heard_frames": self.bridge.audio.heard_frames(), "audio_underrun_ms": self.bridge.audio.underrun_times().iter().map(|u| u.0).collect::<Vec<_>>(), "audio_underrun_updates": self.bridge.audio.underrun_times().iter().map(|u| u.1).collect::<Vec<_>>(), "audio_clock_ms": self.bridge.audio.clock_ms(), "audio_stretch_enabled": crate::stretch::enabled(), "audio_stretch_gap_ms": st.gap_ms, "audio_stretch_worst_gap_ms": st.worst_gap_ms, "audio_stretch_switches": st.switches, "audio_stretch_start_ms": st.starts.iter().map(|x| x.0).collect::<Vec<_>>(), "audio_stretch_start_updates": st.starts.iter().map(|x| x.1).collect::<Vec<_>>(), "audio_stretch_start_queued": st.starts.iter().map(|x| x.2).collect::<Vec<_>>(), "audio_stretch_switch_step": st.switch_step, "audio_stretch_join_step": st.join_step,
            "keys": self.bridge.keys_down(), "message_boxes": self.bridge.message_boxes()
                .into_iter().map(|(t, m)| format!("{t}: {m}")).collect::<Vec<_>>(),
        });
        // what each underrun found (beside the literal: one more key there passes `json!`'s recursion limit)
        let found = self.bridge.audio.underrun_details();
        d["audio_underrun_had"] = json!(found.iter().map(|u| u.0).collect::<Vec<_>>());
        d["audio_underrun_asked"] = json!(found.iter().map(|u| u.1).collect::<Vec<_>>());
        d["audio_underrun_since_push_us"] = json!(found.iter().map(|u| u.2).collect::<Vec<_>>());
        // the mix's buses (B24): one bus at a time or summed, and each bus's state (in `buses::NAMES` order)
        d["audio_bus_mode"] = json!(st.bus_mode);
        d["audio_bus_names"] = json!(crate::buses::NAMES);
        d["audio_bus_realtime"] = json!(st.buses.iter().map(|b| b.realtime).collect::<Vec<_>>());
        d["audio_bus_idle"] = json!(st.buses.iter().map(|b| b.idle).collect::<Vec<_>>());
        d["audio_bus_mixed"] = json!(st.buses.iter().map(|b| b.mixed).collect::<Vec<_>>());
        d["audio_bus_emitted"] = json!(st.buses.iter().map(|b| b.emitted).collect::<Vec<_>>());
        d["audio_bus_queued"] = json!(st.buses.iter().map(|b| b.queued).collect::<Vec<_>>());
        d["audio_bus_held"] = json!(st.buses.iter().map(|b| b.held).collect::<Vec<_>>());
        d["audio_bus_level_in"] = json!(st.buses.iter().map(|b| b.level_in).collect::<Vec<_>>());
        d["audio_bus_level_out"] = json!(st.buses.iter().map(|b| b.level_out).collect::<Vec<_>>());
        // lane B470: each bus as the device got it, after the player's levels (level_out is before them)
        d["audio_bus_level_heard"] = json!(self.bridge.audio.bus_output_levels());
        d["audio_bus_worst_quiet"] = json!(st.buses.iter().map(|b| b.worst_quiet).collect::<Vec<_>>());
        d["audio_bus_dropped"] = json!(st.buses.iter().map(|b| b.dropped).collect::<Vec<_>>());
        d["audio_bus_sum_checked"] = json!(st.bus_sum.0);
        d["audio_bus_sum_worst"] = json!(st.bus_sum.1);
        d["audio_bus_settings"] = json!([crate::buses::enabled(), crate::buses::realtime(crate::buses::MUSIC), crate::buses::realtime(crate::buses::AMBIENCE)]);
        d["movie_slips"] = json!(crate::media::movie_slips());
        let (gap_frames, short_reads) = crate::media::movie_gaps();
        d["movie_gap_frames"] = json!(gap_frames);
        d["movie_short_reads"] = json!(short_reads);
        let (packets, frames) = crate::media::movie_undecoded();
        d["movie_undecoded_packets"] = json!(packets);
        d["movie_undecoded_frames"] = json!(frames);
        let marks = crate::snapshots::global().ticks();
        d["snapshot_updates"] = json!(marks.iter().map(|m| m.0).collect::<Vec<_>>());
        d["snapshot_ticks"] = json!(marks.iter().map(|m| m.1).collect::<Vec<_>>());
        if let Some(s) = shared {
            let snap = crate::state::snapshot(&s);
            d["updates"] = json!(snap.updates);
            d["flips"] = json!(snap.flips);
            d["game_time"] = json!(snap.game_time);
            d["map"] = json!(snap.map);
            d["previous_map"] = json!(snap.previous_map);
            d["entrance"] = json!(snap.entrance);
            d["story"] = json!(snap.story);
            d["event_frame"] = json!(snap.event_frame);
            if let Some(stop) = s.stopped() {
                d["stopped"] = json!(stop.to_string());
            }
        }
        d
    }

    pub(crate) fn snapshot_timestamp_usec(&self, age: f64, valid: bool) -> u64 {
        if !valid {
            return 0;
        }
        self.started
            .elapsed()
            .saturating_sub(Duration::from_secs_f64(age))
            .as_micros()
            .try_into()
            .unwrap_or(u64::MAX)
    }

    pub(crate) fn speed(&self) -> f64 {
        self.shared().map_or_else(
            || {
                *self
                    .boot_speed
                    .lock()
                    .unwrap_or_else(std::sync::PoisonError::into_inner)
            },
            // what was asked, not a movie's cap (the menu steps from it, the settings show it)
            |_| crate::media::requested_speed(),
        )
    }

    /// The speed the game's clock runs at now: the request, or a full-screen movie's cap below it.
    pub(crate) fn running_speed(&self) -> f64 {
        self.shared().map_or_else(|| self.speed(), |s| s.clock.speed())
    }

    pub(crate) fn set_speed(&mut self, speed: f64) -> f64 {
        let range = ffx_host::clock::SPEEDS;
        let speed = if speed.is_nan() {
            1.0
        } else {
            speed.clamp(*range.start(), *range.end())
        };
        let mut pending = self
            .boot_speed
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        *pending = speed;
        // a full-screen movie may cap what the clock runs at (B18 slice 3); the request stays what was asked
        let run = crate::media::set_requested_speed(speed);
        if let Some(s) = self.shared() {
            s.clock.set_speed(run);
            crate::stretch::set_requested(s.clock.speed());
        } else {
            crate::stretch::set_requested(run);
        }
        speed
    }

    fn not_running_reason(&self) -> &'static str {
        if self.shared().is_some() {
            "the game stopped"
        } else {
            "the game has not booted"
        }
    }

    pub(crate) fn set_fast(&mut self, enabled: bool) -> bool {
        let Some(shared) = self.shared().filter(|_| self.running()) else {
            return self.fail(self.not_running_reason());
        };
        self.bridge.audio.set_muted(enabled);
        // an interval of 0 is one millisecond a frame on the virtual clock (lane B222): there the game's own interval
        // (one vsync, 1/59.94 s) stays, so each update still moves game time by a frame
        shared.clock.set_frame_interval((enabled && shared.clock.is_real()).then_some(0.0));
        shared.clock.set_vsync(enabled.then_some(false));
        true
    }

    pub(crate) fn set_paused(&mut self, on: bool) -> bool {
        if !self.running() {
            return self.fail(self.not_running_reason());
        }
        if on && crate::battle_sync::enforced() {
            return self.fail(crate::save_borrow::NOT_WHILE_BORROWED);
        }
        let mut state = self.boundary.state();
        state.requested = on;
        if !on {
            state.steps = 0;
            state.parked = false;
            self.boundary.wake.notify_one();
        }
        true
    }

    pub(crate) fn is_paused(&self) -> bool {
        self.running() && self.boundary.state().parked
    }

    /// Runs `f` while holding the boundary lock if the game thread is currently parked at its
    /// frame boundary (so game memory cannot race with `Script_Run`). Returns `None` if running.
    pub(crate) fn with_parked_boundary<R>(&self, f: impl FnOnce(&Arc<Shared>) -> R) -> Option<R> {
        if !self.running() {
            return None;
        }
        let shared = self.shared()?;
        let state = self.boundary.state();
        if state.parked && !state.stopping {
            Some(f(&shared))
        } else {
            None
        }
    }

    pub(crate) fn is_pause_held(&self) -> bool {
        let state = self.boundary.state();
        self.running() && (state.parked || state.requested)
    }

    pub(crate) fn step(&mut self, n: u32) -> bool {
        if !self.running() {
            return self.fail(self.not_running_reason());
        }
        {
            let mut state = self.boundary.state();
            if state.requested
                && n != 0
                && let Some(total) = state.steps.checked_add(n)
            {
                state.steps = total;
                state.parked = false;
                self.boundary.wake.notify_one();
                return true;
            }
        }
        self.fail("step requires pause and a positive in-range update count")
    }

    /// Run a job on the game thread where a pause parks it (lane B545): at once when it is
    /// parked, otherwise at the boundary where it parks next, and no update runs for it. While
    /// the game runs, or when a step is asked before that park, it is an ordinary boundary job
    /// ([`Self::enqueue_boundary_job`]) and the update that follows runs it. The job gets the
    /// shared host state, never an `Exec`: a park has none.
    pub(crate) fn enqueue_park_job(
        &mut self,
        job: impl FnOnce(&Shared) -> Result<String, String> + Send + 'static,
    ) -> bool {
        if self.shared().is_none() || !self.running() {
            return self.fail(self.not_running_reason());
        }
        let mut state = self.boundary.state();
        if ParkState::parks_next(&state) {
            state.at_park.push(Box::new(job));
            // A thread parked already comes back to the top of its loop and runs what waits there.
            self.boundary.wake.notify_one();
        } else {
            state.pending.push(Box::new(move |exec| job(exec.shared().as_ref())));
        }
        true
    }

    /// Tests only (lane B545): dev eval on for this game. `ffxu_enable_dev_eval` is spent by
    /// whichever start follows it in the process, and parallel tests start games too.
    #[cfg(test)]
    pub(crate) fn allow_dev_eval_for_test(&mut self) {
        self.dev_eval = true;
    }

    /// Run a job on the game thread at the next permitted update. A pending
    /// job wakes a paused boundary for one update without resuming the game.
    #[allow(dead_code)] // Used by the PC-menu ABI when that lane lands.
    pub(crate) fn enqueue_boundary_job(
        &mut self,
        job: impl FnOnce(&mut Exec) -> Result<String, String> + Send + 'static,
    ) -> bool {
        if self.shared().is_none() || !self.running() {
            return self.fail(self.not_running_reason());
        }
        let mut state = self.boundary.state();
        state.pending.push(Box::new(job));
        state.parked = false;
        self.boundary.wake.notify_one();
        true
    }

    fn enqueue(&mut self, job: Job) -> bool {
        if job.refused() {
            return self.fail(crate::save_borrow::NOT_WHILE_BORROWED);
        }
        if self.shared().is_none() || !self.running() {
            return self.fail(self.not_running_reason());
        }
        self.inbox
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .push(job);
        true
    }

    pub(crate) fn request(&mut self, request: Request) -> bool {
        self.enqueue(Job::Request(request))
    }

    /// Cheap main-thread pre-check for `ffxu_map_jump_check`: returns `None` when a jump to
    /// `(map, entrance)` would be allowed right now, else the refusal text. Until the game thread has read the gate
    /// since the last ask (the read runs only while asked), the text is "checking the game's state".
    pub(crate) fn check_map_jump(&self, map: i32, entrance: i32) -> Option<String> {
        self.check_map_jump_with(map, entrance, true)
    }

    fn check_map_jump_with(&self, map: i32, entrance: i32, cold_refuses: bool) -> Option<String> {
        if let Err(err) = crate::map_jump::check_target(map, entrance) {
            return Some(err);
        }
        if self.shared().is_none() || !self.running() {
            return Some(self.not_running_reason().into());
        }
        if self.is_paused() {
            return Some("cannot warp while the game is paused".into());
        }
        crate::map_jump::want();
        let Some(gate) = crate::map_jump::cached_gate() else {
            return cold_refuses.then(|| "checking the game's state".into());
        };
        crate::map_jump::check_gate(&gate).err().map(str::to_owned)
    }

    /// Validates and queues `AtelSetEventJump2(map, entrance, 0)` on the game thread at the next
    /// frame boundary (lane B66). Returns `true` when queued; sets `self.error` when refused. A gate not read yet
    /// doesn't refuse here: the job reads it live on the game thread before it jumps.
    pub(crate) fn request_map_jump(&mut self, map: i32, entrance: i32) -> bool {
        if let Some(reason) = self.check_map_jump_with(map, entrance, false) {
            return self.fail(&reason);
        }
        let (target_map, target_entrance) = match crate::map_jump::check_target(map, entrance) {
            Ok(v) => v,
            Err(reason) => return self.fail(&reason),
        };
        self.enqueue_boundary_job(move |exec| {
            crate::map_jump::execute_on_game_thread(exec, target_map, target_entrance)
        })
    }

    /// Lane B614: takes the player to (`room`, `entrance`) for a mod, at the next frame boundary, or why not. The target
    /// is checked against the room's own entrance table, and the field's state as it stands now: a mod asks once, on its
    /// player's choice, so there is no gate read ahead for it (`map_jump::cached_gate`). The job checks both again.
    pub(crate) fn field_warp(&mut self, room: i32, entrance: i32) -> Result<(), String> {
        let entrances = u16::try_from(room).ok().and_then(|r| crate::classic::classic().room_entrances(r));
        let (map, entrance) = crate::map_jump::check_mod_target(room, entrance, entrances.as_deref().map(Vec::as_slice))?;
        let Some(shared) = self.shared().filter(|_| self.running()) else {
            return Err(self.not_running_reason().into());
        };
        if self.is_paused() {
            return Err("cannot warp while the game is paused".into());
        }
        crate::map_jump::check_gate(&crate::map_jump::read_gate(shared.arena()))?;
        if self.enqueue_boundary_job(move |exec| crate::map_jump::execute_on_game_thread(exec, map, entrance)) {
            Ok(())
        } else {
            Err(self.error.clone())
        }
    }

    /// Live save-file fields for the room graph's visited, current, and airship-unlock indicators
    /// (lane B137). Read on demand from `g_SaveData`; zero per-frame cost when the graph is closed.
    pub(crate) fn room_graph_save_state(&self) -> Option<String> {
        let shared = self.shared()?;
        let state = crate::map_jump::read_save_state(shared.arena())?;
        Some(crate::map_jump::save_state_to_json(&state))
    }

    pub(crate) fn set_battle_party(&mut self, party: [u8; 8]) -> bool {
        self.enqueue(Job::Party(party))
    }

    /// Queues the self-check's full Overdrive gauge for `actor`; refused at
    /// once outside a self-check (lane B21).
    pub(crate) fn fill_gauge_for_self_check(&mut self, actor: u32) -> bool {
        if !self_check_with_gauge() {
            eprintln!("ffx: full Overdrive gauge refused: no self-check is running");
            return self.fail("full Overdrive gauge refused: no self-check is running");
        }
        self.enqueue(Job::FullGauge(actor, 0))
    }

    /// Queues unlocking all four of Wakka's Slots commands (`0x3074..=0x3077`)
    /// for `--selftest-overdrive`; refused at once outside that self-check.
    pub(crate) fn unlock_wakka_reels_for_self_check(&mut self) -> bool {
        if !crate::overdrive::self_check_running(std::env::args_os()) {
            eprintln!("ffx: unlock Wakka reels refused: no self-check is running");
            return self.fail("unlock Wakka reels refused: no self-check is running");
        }
        self.enqueue(Job::UnlockWakkaReels)
    }

    /// Lane B383 (self-checks only): queues setting `SAVE_MENU` bit `0x800` (Aeons: Normal)
    /// for `--bench-full-summons`; refused outside that flag.
    pub(crate) fn enable_full_summons_for_self_check(&mut self) -> bool {
        if !crate::battle::full_summons_check_running(std::env::args_os()) {
            eprintln!("ffx: full summons refused: --bench-full-summons is not active");
            return self.fail("full summons refused: --bench-full-summons is not active");
        }
        self.enqueue(Job::FullSummons)
    }

    /// Lane B289 (self-checks only): queues seeding Monster Arena unlock flags
    /// and sample captures for `--selftest-arena`; refused outside that check.
    pub(crate) fn seed_arena_for_self_check(&mut self, unlocked: bool) -> bool {
        if !crate::arena_captures::self_check_running(std::env::args_os()) {
            eprintln!("ffx: arena seed refused: no --selftest-arena is running");
            return self.fail("arena seed refused: no --selftest-arena is running");
        }
        self.enqueue(Job::SeedArena(unlocked))
    }

    /// Developer shortcut (lane B92, gated by lane B310): queues winning the
    /// active battle through the game's own end-of-battle path
    /// (`crate::battle::win_battle`); refused unless development battle wins
    /// were enabled at start (`ffxu_enable_dev_battle_win`).
    pub(crate) fn request_battle_win(&mut self) -> bool {
        if let Err(reason) = crate::battle::check_win_battle_allowed(self.dev_battle_win) {
            eprintln!("ffx: {reason}");
            return self.fail(reason);
        }
        self.enqueue(Job::WinBattle)
    }

    /// Lane B565: queues ending the active battle as the party falling
    /// (`crate::battle::lose_battle`). Refused unless development battle wins
    /// were enabled at start and the process was started with `--selftest-wipe`.
    pub(crate) fn request_battle_lose(&mut self) -> bool {
        if let Err(reason) = crate::battle::check_win_battle_allowed(self.dev_battle_win) {
            eprintln!("ffx: {reason}");
            return self.fail(reason);
        }
        if !crate::battle::selftest_wipe_running(std::env::args_os()) {
            let reason = "battle lose refused: --selftest-wipe is not set";
            eprintln!("ffx: {reason}");
            return self.fail(reason);
        }
        self.enqueue(Job::LoseBattle)
    }

    /// Lua eval read (lane B530): bytes from the host arena at `addr` (rebased from its
    /// `ffx.sym` address). Returns the count copied; `None` on refusal (see `self.error`).
    /// Fail-closed unless dev eval was enabled at start (`ffxu_enable_dev_eval`).
    pub(crate) fn dev_eval_enabled(&self) -> bool {
        self.dev_eval
    }

    pub(crate) fn eval_memory_read(&mut self, addr: u32, out: &mut [u8]) -> Option<usize> {
        if !self.dev_eval {
            self.fail("eval memory refused: development builds only (no --lua-eval)");
            return None;
        }
        let Some(shared) = self.shared() else {
            self.fail(self.not_running_reason());
            return None;
        };
        match eval_read(&shared, self.dev_eval, addr, out) {
            Ok(n) => Some(n),
            Err(reason) => {
                self.fail(&reason);
                None
            }
        }
    }

    /// Lua eval write (lane B530): queues the write on the game thread at its frame
    /// boundary. While paused it is a park job (lane B545): the game thread applies it where it
    /// parks (at once when parked), and no update runs for it. Refused here (nothing queued)
    /// without dev eval, for a length over 4096 or an address outside the game image; an
    /// unmapped range is refused by the job.
    /// The outcome waits in the eval slot for [`Self::take_eval_write_result`], never in
    /// `ffxu_request_results`.
    pub(crate) fn eval_memory_write(&mut self, addr: u32, data: Vec<u8>) -> bool {
        if !self.dev_eval {
            return self.fail("eval write refused: development builds only (no --lua-eval)");
        }
        if data.is_empty() || data.len() > EVAL_MAX_BYTES {
            return self.fail("eval write refused: the length must be 1 to 4096");
        }
        if eval_rebase(addr).is_none() {
            return self.fail("eval write refused: address outside the game image");
        }
        if let Ok(mut pending) = EVAL_WRITE_OUTCOMES.lock() {
            pending.clear(); // an outcome nobody waited for (a call that was ended early)
        }
        let dev_eval = self.dev_eval;
        self.enqueue_park_job(move |shared| {
            let line =
                eval_write_arena(shared.arena(), dev_eval, addr, &data).unwrap_or_else(|reason| reason);
            eprintln!("ffx: {line}");
            if let Ok(mut pending) = EVAL_WRITE_OUTCOMES.lock() {
                pending.push_back(line);
            }
            Ok(String::new()) // reported above: nothing for the shared results queue
        })
    }

    /// Lua eval (lane B530): the outcome of the queued write, or an empty string until
    /// the game thread has reached its frame boundary. The eval pump reads it once a
    /// frame; nothing else does. Handed over only when `cap` bytes hold all of it: the
    /// text convention answers a short buffer with the full length and the caller asks
    /// again, so an outcome that did not fit must still be there ([`take_if_fits`]).
    pub(crate) fn take_eval_write_result(&self, cap: u32) -> String {
        EVAL_WRITE_OUTCOMES
            .lock()
            .ok()
            .map(|mut pending| take_if_fits(&mut pending, cap as usize))
            .unwrap_or_default()
    }

    /// Lane B326 (zombie-pulse): development self-test only; sets a battle
    /// actor's status flags via `op_et_astatus_effect_off` + `MsStatusEffectCheck`
    /// on the game main thread. Refused unless both `dev_battle_win` was enabled
    /// at start and `--selftest-status-tint` is active.
    pub(crate) fn dev_set_battle_status(
        &mut self,
        actor_index: u32,
        status1: u16,
        stone: u8,
        status2: u16,
    ) -> bool {
        let dev_allowed = self.dev_battle_win;
        let check_running = crate::actor_hsv::status_tint_check_running(std::env::args_os());
        if !dev_allowed || !check_running {
            let reason = "status set refused: development status-tint self-check only";
            eprintln!("ffx: {reason}");
            return self.fail(reason);
        }
        self.enqueue_boundary_job(move |exec| {
            crate::actor_hsv::set_battle_status_for_self_check(
                exec,
                dev_allowed,
                check_running,
                actor_index,
                status1,
                stone,
                status2,
            )
        })
    }

    /// Lane B580 (endgame-battle-ui): queues clearing the party's eternal
    /// Auto-Life (`+0x3b` and statuses-2 bit `0x200`) on the game main thread
    /// at the next frame boundary, for the `no-auto-life` mod's option.
    /// Refused at once with no game running; refused outside a battle on the
    /// game thread.
    pub(crate) fn clear_party_eternal_autolife(&mut self) -> bool {
        if !self.running() {
            return self.fail("clear eternal Auto-Life: the game is not running");
        }
        self.enqueue_boundary_job(|exec| {
            let cleared = crate::actor_hsv::clear_party_eternal_autolife(exec)?;
            Ok(format!("clear eternal Auto-Life: {cleared} actor(s)"))
        })
    }

    pub(crate) fn request_battle_leave(&mut self) -> bool {
        self.enqueue(Job::LeaveBattle)
    }

    /// Lane B178: queues Firestrike on characters `chrs`' equipped weapons;
    /// refused at once outside the weapon-fire self-check.
    pub(crate) fn give_firestrike_for_self_check(&mut self, chrs: Vec<u32>) -> bool {
        if !crate::battle::weapon_fire_check_running(std::env::args_os()) {
            eprintln!("ffx: Firestrike refused: no weapon-fire self-check is running");
            return self.fail("Firestrike refused: no weapon-fire self-check is running");
        }
        self.enqueue(Job::Firestrike(chrs))
    }

    /// Lane B291: queues Capture on characters `chrs`' equipped weapons;
    /// refused at once outside the capture-helper self-check.
    pub(crate) fn give_capture_for_self_check(&mut self, chrs: Vec<u32>) -> bool {
        if !crate::battle::capture_check_running(std::env::args_os()) {
            eprintln!("ffx: Capture refused: no capture-helper self-check is running");
            return self.fail("Capture refused: no capture-helper self-check is running");
        }
        self.enqueue(Job::Capture(chrs))
    }
}

/// A self-check that may fill an Overdrive gauge runs: the battle UI's (lane
/// B21) or the Overdrive screens' (lane B28).
fn self_check_with_gauge() -> bool {
    crate::battle::self_check_running(std::env::args_os())
        || crate::overdrive::self_check_running(std::env::args_os())
        || crate::mix::self_check_running(std::env::args_os())
        || crate::save_editor::self_check_running(std::env::args_os())
}

/// Why the game failed to boot or ended with an error, else the last rejected
/// call. A game that ended with an error wins over an older rejected request,
/// so the frontend reports the real cause once the game stops.
fn last_error_of(rejected: &str, outcome: Option<&str>) -> String {
    outcome
        .filter(|s| !ended_normally(s))
        .unwrap_or(rejected)
        .to_owned()
}

/// An outcome that is not a failure: the game returned, or a milestone (the
/// frontend's stop, the game's own `exit`) ended it. Everything else (a failed
/// thread with its address, a hang, a used-up budget, an error, a boot
/// failure, a panic) is the reason the game stopped.
fn ended_normally(outcome: &str) -> bool {
    outcome == "returned" || outcome.starts_with("milestone: ")
}

/// The line the game thread prints when it ends: the outcome and the host's
/// last few notes (at most [`ENDED_NOTES`]).
fn ended_report(outcome: &str, notes: &[String]) -> String {
    let mut line = format!("ffx: the game thread ended: {outcome}");
    let skip = notes.len().saturating_sub(ENDED_NOTES);
    for note in &notes[skip..] {
        line.push_str("\nffx:   host note: ");
        line.push_str(note);
    }
    line
}
const ENDED_NOTES: usize = 6;

/// Lane B606: the answer to a developer save asked for in game over while the battle tap is armed.
const DEVSAVE_IN_GAME_OVER: &str = "developer save refused: the battle is in game over; dismiss its screen first";

// The host invokes observers on the game main thread immediately before its
// request queue. Dispatch both party and battle here so a request cannot slip
// past its preceding party update between the observer and request processing.
fn install_dispatcher(shared: &Arc<Shared>, inbox: Inbox, results: Results, dev_battle_win: bool) {
    let serve = dispatcher(Arc::downgrade(shared), inbox, results, dev_battle_win);
    shared.observers.add(Arc::new(move |_| serve()));
}

/// Serves what the inbox holds; the outcomes go to `results`.
fn dispatcher(weak: Weak<Shared>, inbox: Inbox, results: Results, dev_battle_win: bool) -> impl Fn() + Send + Sync {
    move || {
        let jobs = std::mem::take(
            &mut *inbox
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner),
        );
        let Some(shared) = weak.upgrade() else { return };
        // a full gauge waits for the battle's first turn menu (its depth byte 0)
        let (jobs, later): (Vec<Job>, Vec<Job>) = jobs.into_iter().partition(|j| {
            !matches!(j, Job::FullGauge(..)) || crate::battle::first_turn_menu(shared.arena())
        });
        if !later.is_empty() {
            inbox
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner)
                .extend(later);
        }
        let mut jobs = jobs.into_iter();
        while let Some(job) = jobs.next() {
            // Lane B601: asked for before the borrow.
            if job.refused() {
                report_job(Err(crate::save_borrow::NOT_WHILE_BORROWED.into()), &results);
                continue;
            }
            // lane B606: a developer save asked for in a battle waits until it is left (the tap armed), and what was
            // asked for after it waits with it; in game over it is refused, since nothing here ends that
            if matches!(job, Job::Request(Request::DevSave(_))) {
                use crate::battle_sync::LeaveFirst;
                match crate::battle_sync::leave_first(&shared) {
                    LeaveFirst::Go => {}
                    LeaveFirst::Wait => {
                        let mut inbox = inbox.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
                        inbox.splice(0..0, std::iter::once(job).chain(jobs));
                        break;
                    }
                    LeaveFirst::GameOver => {
                        report_and_log(Err(DEVSAVE_IN_GAME_OVER.into()), &results);
                        continue;
                    }
                }
            }
            match job {
                Job::FullGauge(actor, tries) => {
                    let mut mem = ffx_host::arena::ArenaMem {
                        arena: Arc::clone(shared.arena()),
                    };
                    let done = crate::battle::fill_gauge_for_self_check(
                        &mut mem,
                        self_check_with_gauge(),
                        actor,
                    );
                    // the actor's record may still be filling in at the first menu: asked again for 600 updates
                    if done.as_ref().is_err_and(|e| e.contains("no full mark")) && tries < 600 {
                        inbox
                            .lock()
                            .unwrap_or_else(std::sync::PoisonError::into_inner)
                            .push(Job::FullGauge(actor, tries + 1));
                        continue;
                    }
                    report_and_log(done, &results);
                }
                Job::Firestrike(chrs) => {
                    let mut mem = ffx_host::arena::ArenaMem {
                        arena: Arc::clone(shared.arena()),
                    };
                    let running = crate::battle::weapon_fire_check_running(std::env::args_os());
                    for chr in chrs {
                        let done = crate::battle::give_firestrike_for_self_check(&mut mem, running, chr);
                        report_and_log(done, &results);
                    }
                }
                Job::Capture(chrs) => {
                    let mut mem = ffx_host::arena::ArenaMem {
                        arena: Arc::clone(shared.arena()),
                    };
                    let running = crate::battle::capture_check_running(std::env::args_os());
                    for chr in chrs {
                        let done = crate::battle::give_capture_for_self_check(&mut mem, running, chr);
                        report_and_log(done, &results);
                    }
                }
                Job::UnlockWakkaReels => {
                    let mut mem = ffx_host::arena::ArenaMem {
                        arena: Arc::clone(shared.arena()),
                    };
                    let done = crate::overdrive::unlock_wakka_reels_for_self_check(
                        &mut mem,
                        crate::overdrive::self_check_running(std::env::args_os()),
                    );
                    report_and_log(done, &results);
                }
                Job::FullSummons => {
                    let mut mem = ffx_host::arena::ArenaMem {
                        arena: Arc::clone(shared.arena()),
                    };
                    let done = crate::battle::enable_full_summons_for_self_check(
                        &mut mem,
                        crate::battle::full_summons_check_running(std::env::args_os()),
                    );
                    report_and_log(done, &results);
                }
                Job::SeedArena(unlocked) => {
                    let mut mem = ffx_host::arena::ArenaMem {
                        arena: Arc::clone(shared.arena()),
                    };
                    let done = crate::arena_captures::seed_for_self_check(
                        &mut mem,
                        unlocked,
                        crate::arena_captures::self_check_running(std::env::args_os()),
                    );
                    report_and_log(done, &results);
                }
                Job::Party(party) => {
                    shared.arena().write_bytes(0x0113_07e8, &party);
                    report_job(Ok("battle party updated".into()), &results);
                }
                Job::WinBattle => {
                    let mut mem = ffx_host::arena::ArenaMem {
                        arena: Arc::clone(shared.arena()),
                    };
                    report_and_log(crate::battle::win_battle(&mut mem, dev_battle_win), &results);
                }
                Job::LoseBattle => {
                    let mut mem = ffx_host::arena::ArenaMem {
                        arena: Arc::clone(shared.arena()),
                    };
                    report_and_log(crate::battle::lose_battle(&mut mem, dev_battle_win), &results);
                }
                Job::LeaveBattle => {
                    crate::overdrive_sync::leave(); // lane mp-overdrive: an Overdrive held for another player holds the battle
                    let mut mem = ffx_host::arena::ArenaMem {
                        arena: Arc::clone(shared.arena()),
                    };
                    let now = shared.clock.frame();
                    report_and_log(crate::battle_sync::leaving(&mut mem, now, crate::battle::leave_battle), &results);
                }
                Job::Request(request) => {
                    if matches!(request, Request::DevSave(_)) {
                        crate::atel_breaks::note_devsave_request();
                    }
                    // lane B490: a developer save, once its request is answered, has the sphere grid's totals
                    // rebuilt straight after the frame boundary its reply arrives at (crate::devboot)
                    let devsave = match request {
                        Request::DevSave(n) => u32::try_from(n).ok(),
                        _ => None,
                    };
                    let results = Arc::clone(&results);
                    shared.requests.push(
                        request,
                        Box::new(move |r| {
                            if r.is_ok() && let Some(n) = devsave {
                                crate::devboot::loaded(n);
                                crate::save_borrow::replaced(); // lane B601
                            }
                            report_job(r, &results);
                        }),
                    );
                }
            }
        }
    }
}

/// Lane B222: `FFXU_VIRTUAL_CLOCK=1` runs the game on ffx-host's virtual clock (a test seam; the player never sets it).
fn virtual_clock_requested() -> bool {
    std::env::var("FFXU_VIRTUAL_CLOCK").is_ok_and(|v| v == "1")
}

fn run_game(
    exe: PathBuf,
    documents: PathBuf,
    native_opening: bool,
    shared: &Mutex<Option<Arc<Shared>>>,
    boot_speed: &Mutex<f64>,
    dispatcher: (Inbox, Results, bool),
    boundary: Arc<Boundary>,
) -> String {
    let opts = ffx_host::Options {
        documents: Some(documents.clone()),
        gfx: ffx_host::gfx::Config {
            no_record: true,
            ..Default::default()
        },
        // lane N3: the audit's runs step game time by the updates alone; lane B222: so do the tests that set
        // `FFXU_VIRTUAL_CLOCK=1` (the fast-paths battle A/B), whose runs must not depend on the host's load
        real_clock: !crate::world_audit::enabled() && !virtual_clock_requested(),
        skip_opening: !native_opening,
        ..Default::default()
    };
    let mut table = ffx_host::ports::table();
    let mut census = crate::hook_census::Tracker::begin(&table);
    census.track("game", &mut table, |t| {
        assert!(t.chain(0x0064_8ff0, Link::Rust(run_frame_jobs)));
    });
    census.track("esc", &mut table, crate::esc::register);
    census.track("flash", &mut table, crate::flash::register);
    census.track("media", &mut table, crate::media::register);
    census.track("movie_eof", &mut table, crate::movie_eof::register);
    census.track("scene_thunks", &mut table, crate::scene_thunks::register); // lane B220 (farplane-stop): g_PhyreScene map-object thunks
    census.track("fmod_trace", &mut table, crate::fmod_trace::register);
    census.track("cursor_sound", &mut table, crate::cursor_sound::register); // lane B476: the game's FMOD queue (cursor sound)
    census.track("cloth_note", &mut table, crate::cloth_note::register);
    let atel_stall = crate::abi::diagnostics::atel_stall_enabled();
    census.track("abi/saves", &mut table, |t| {
        crate::abi::saves::register(t, &documents);
    });
    census.track("fxevents", &mut table, crate::fxevents::register);
    census.track("fxglow", &mut table, crate::fxglow::register);
    census.track("dream", &mut table, crate::dream::register); // lane B23: the flashback filter's quads
    census.track("shatter", &mut table, crate::shatter::register); // lane B23: the battle-entry transition's pieces
    census.track("battle_sync", &mut table, crate::battle_sync::register); // lane B603: the battle tap (before entry: its forced kind first)
    census.track("entry", &mut table, crate::entry::register); // lane B512: the story battles' entry effect (the swirl)
    census.track("encounter_gate", &mut table, crate::encounter_gate::register); // lane B614: after battle_sync and entry, so it runs before them
    census.track("abi/pickups", &mut table, crate::abi::pickups::register);
    crate::mix::reset(); // lane B421: clear transient Mix pending/events before boot
    crate::devboot::reset(); // lane B490: no developer save's rebuild waits at a new run
    census.track("mix", &mut table, crate::mix::register); // lane B421: observe Rikku's Mix execution
    crate::input_timing::reset(); // lane B333: fresh real-time input clock and TOGetPadStatus tracker
    census.track("input_timing", &mut table, crate::input_timing::register); // lane B333: real-time input repeat clock & edge continuity
    census.track("input_trace", &mut table, crate::input_trace::register); // lane B333: opt-in per-pad-tick trace (FFXU_INPUT_TRACE=1 only)
    census.track("msg_skip", &mut table, crate::msg_skip::register); // lane B98: message lock diagnostics and fast dismiss
    census.track("menu_select", &mut table, crate::menu_select::register); // lane menu-instant-select: after msg_skip, which then sees its Confirm as a press
    census.track("voice_cue", &mut table, crate::voice_cue::register); // lane B510: a voice line whose window closes before its start
    census.track("orbit_camera", &mut table, crate::orbit_camera::register); // lane B380: ambient polar camera orbits at x1 speed
    census.track("ap_share", &mut table, crate::ap_share::register); // optional full-party AP share at battle end
    census.track("steals", &mut table, crate::battle::register_steals); // lane B430: the steals of each command's calculation
    census.track("aeon_place", &mut table, crate::aeon_place::register); // lane B576: aeon places past the stage's table moved onto it
    census.track("summon_wait", &mut table, crate::summon_wait::register); // lane B434: a summoner's approach that cannot arrive ends after a bound
    census.track("autobattle", &mut table, crate::autobattle::register); // lane B432: Smarter Autobattle pad hooks
    census.track("overdrive_sync", &mut table, crate::overdrive_sync::register); // lane mp-overdrive: a shared battle's Overdrive mini-games
    census.track("speed_up", &mut table, crate::speed_up::register); // lane B351: speed above x1 folds ticks in every room (before host_cost, which counts its answer)
    census.track("host_cost", &mut table, crate::host_cost::register); // lane N3 + B433: always chained, atomic-gated (off = no recording)
    census.track("load_stalls", &mut table, crate::load_stalls::register); // lane B206: load-stall diagnostics & fixes
    census.track("world_skip", &mut table, crate::world_skip::register); // lane N3: the game's world draw, which FFXU never shows
    census.track("skeleton_bounds", &mut table, crate::skeleton_bounds::register); // lane B195: native fast path for updateBoundsFromSkeleton
    census.track("calc_element", &mut table, crate::calc_element::register); // lane B195: native fast path for Ch_CalcElement
    census.track("vfx_cull", &mut table, crate::vfx_cull::register); // lane B110: field-effect camera cull bypass for own cameras
    census.track("vfx_actors", &mut table, crate::vfx_actors::register); // lane B181: VFX-drawn / mesh-alpha characters (aeon KO/dismiss/summon)
    census.track("mesh_matrices", &mut table, crate::mesh_matrices::register); // lane B419: off-world character slots and graphicAddMeshMatrix draws
    census.track("rwtt", &mut table, crate::rwtt::register); // lane B354: Render World To Texture camera state observer
    census.track("actor_hsv", &mut table, crate::actor_hsv::register); // lane B193: per-character HSV pass state and Petrify (stone) status
    census.track("hidden", &mut table, crate::hidden::register); // lane B69: the draw's leaves skipped while minimized
    census.track("tex_audit", &mut table, crate::tex_audit::register); // lane B112: only with FFXU_LOG_TEX_SIZES=1
    census.track("atel_shadow", &mut table, crate::atel_shadow::register); // lane C2: only after ffxu_enable_atel_shadow
    let _ = census.track("file_mods", &mut table, crate::file_mods::setup_at_boot); // lane B134: boot-time file mods + live overlay
    census.track("battle_routes", &mut table, crate::battle_routes::register); // lane B598: census-only links on the six multiplayer hooks
    census.track("scene_actors", &mut table, crate::scene_actors::register); // lane mp-scene-actors: characters lent to a mod
    #[cfg(test)]
    tests::keep_foreign_frees_small(&mut table);
    census.finish(&mut table); // lane B255: outer fire-count hooks only when --hook-census / FFXU_HOOK_CENSUS=1
    let mut exec = match ffx_host::boot_opts(&exe, table, &opts) {
        Ok(e) => e,
        Err(e) => return format!("boot: {e}"),
    };
    let s = exec.shared();
    // lane B360: load arms_rate.bin read-only from FFX_Data.vbf at boot so battle results rows show
    // equipment sell values immediately without needing a weapon shop visit first.
    if let Some(game_dir) = exe.parent() {
        crate::shop::load_gear_prices_from_game(game_dir, s.arena());
        crate::mix::load_table_from_game(game_dir); // lane B421: load prepare.bin read-only from FFX_Data.vbf
    }
    // lane N3: the host's own sampler (CPU addresses and host entries of the main thread) for the cost measurement
    if crate::host_cost::enabled() && std::env::var_os("FFX_HOST_SAMPLE").is_some() {
        ffx_host::sample::start_global(s);
    }
    // Lane R1: before the snapshots' observer, so an update's draw owners are
    // stored before its snapshot can be read (a frontend asks for both)
    crate::fxevents::observe(s);
    // lane B181: VFX-drawn / mesh-alpha characters, stored before the snapshot it goes with is published
    crate::vfx_actors::observe(s);
    // lane B419: off-world character slots and graphicAddMeshMatrix draws, stored before the snapshot it goes with is published
    crate::mesh_matrices::observe(s);
    // lane B193: per-character HSV pass state and stone status, stored before the snapshot it goes with is published
    crate::actor_hsv::observe(s);
    // before the snapshot is published: the windows it hides are known when Unity reads it (lane B16)
    crate::abi::pickups::observe(s);
    // lane B344: the cutscene skip's Confirm for the next update (after the toasts' windows it leaves alone)
    crate::cutscene_skip::observe(s);
    // lane B28: the Overdrive mini-game's window, stored before the snapshot it goes with is published
    crate::overdrive::observe(s);
    // lane B163: whether a timed mini-game runs (after the Overdrive window it reads)
    crate::minigame::observe(s);
    // lane B434: --summon-trace command-state trace (nothing registered otherwise)
    crate::summon_trace::observe(s);
    crate::summon_trace::observe_stillness(s); // lane B434 review: the load's forced end waits for a still battle
    // lane B32: the sphere grid's zoom and open panel, likewise before its snapshot
    crate::sphere_grid::observe(s);
    // lane B48: Sensor and Scan (Libra) state, stored before the snapshot it goes with is published
    crate::sensor::observe(s);
    // lane B102: active item/weapon shop state, stored before the snapshot it goes with is published
    crate::shop::observe(s);
    // lane B289: Monster Arena / sa_menu (slot 0xb) and capture counts (shared with B291)
    crate::arena_captures::observe(s);
    crate::arena::observe(s);
    // lane B117: Triangle-menu Formation page state, stored before the snapshot it goes with is published
    crate::formation::observe(s);
    // lane B283: auto Tech Copy, before the blitz record so it carries this update's counts
    crate::blitz_techcopy::observe(s);
    // lane B154: the blitzball match's state, likewise
    crate::blitz::observe(s);
    // lane B153: Triangle-menu Equipment page state, stored before the snapshot it goes with is published
    crate::equipment::observe(s);
    // lane B449: g_Equipment as the newest update left it (only while the auto-sale watch asks for it)
    crate::equipment_table::observe(s);
    // lane B182: the results screen's gear won (abilities, owner) for its hover card
    crate::spoil_gear::observe(s);
    // lane B150: the Triangle menu's character selects (member select, target window, member pages)
    crate::party_picker::observe(s);
    // lane B151: Triangle › Items page state, stored before the snapshot it goes with is published
    crate::items::observe(s);
    // lane B152: the Abilities page, likewise
    crate::abilities::observe(s);
    // lane B196: the aeon / customise / unnamed menu slots (the tutorials' screens)
    crate::extra_menus::observe(s);
    // lane B162: Triangle › Status & Overdrive page state, stored before the snapshot is published
    crate::status_overdrive::observe(s);
    // lane B164/B214: 2D layer alpha, offset/scale and UI prerender flags, kept (and counted) before the
    // snapshot is published: a frontend drawing an update always finds that update's states
    crate::layer_state::observe(s);
    crate::snapshots::observe(s);
    crate::battle::observe(s);
    crate::autobattle::observe(s); // lane B432: Smarter Autobattle turn/enemy/command state
    crate::texanim::observe(s); // lane B19: the frame each texture animation shows
    crate::char_texanim::observe(s); // lane B324: active character texture animation layers
    crate::dream::observe(s); // lane B23: files each update's flashback filter quads
    crate::shatter::observe(s); // lane B23: files each update's battle-entry transition
    crate::entry::observe(s); // lane B512: files each update's story-battle entry effect
    crate::parts::observe(s); // lane B22: the parts of each character the game hides
    crate::atel_breaks::install_hooks(); // lane B73: story-progress watch and 0x40 breakpoint hooks
    crate::atel_stall::observe(s, atel_stall); // lane B68: shared frame-boundary worker sampler + stall check
    crate::atel_shadow::observe(s); // lane C2: files the update's Atel record before the lockstep park
    if std::env::var_os("FFX_NO_VFX").is_none() {
        s.vfx.set_enabled(true);
        crate::fxowner::observe(s);
    }
    if std::env::var_os("FFX_NO_CLOTH").is_none() {
        s.cloth.set_enabled(true);
    }
    let weak = Arc::downgrade(s);
    if let Some(stop_at) = std::env::var("FFXU_STOP_GAME_AT")
        .ok()
        .and_then(|v| v.parse::<f64>().ok())
        .filter(|v| v.is_finite() && *v >= 0.0)
    {
        let stop_weak = Arc::downgrade(s);
        let stop_started = Instant::now();
        let triggered = std::sync::atomic::AtomicBool::new(false);
        s.observers.add(Arc::new(move |_| {
            if stop_started.elapsed().as_secs_f64() >= stop_at
                && !triggered.swap(true, std::sync::atomic::Ordering::AcqRel)
                && let Some(s) = stop_weak.upgrade()
            {
                s.stop_all(Stop::Failed(
                    format!("stopped on purpose (--stop-game-at={stop_at})"),
                    0,
                ));
            }
        }));
    }
    s.observers.add(Arc::new(move |_| {
        if let Some(s) = weak.upgrade() {
            boundary.wait_at_frame(&s);
        }
    }));
    install_dispatcher(s, dispatcher.0, dispatcher.1, dispatcher.2);
    // lane N3: last, so it hashes what every other observer published for the update
    if let Some(bridge) = BRIDGE.get() {
        crate::world_audit::observe(s, Arc::clone(bridge));
    }
    {
        let speed = boot_speed
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        s.clock.set_speed(crate::media::set_requested_speed(*speed));
        crate::stretch::set_requested(s.clock.speed());
        if let Ok(mut slot) = shared.lock() {
            *slot = Some(Arc::clone(s));
        }
    }
    let outcome = match exec.run_entry() {
        Ok(stop) => stop.to_string(),
        Err(e) => format!("error: {e}"),
    };
    crate::load_stalls::report_at_quit(); // lane B209: `verify=N/M` once whenever verify is on
    crate::hook_census::report_at_quit(); // lane B255: per-hook fire counts when --hook-census / FFXU_HOOK_CENSUS=1
    outcome
}

#[cfg(test)]
pub(crate) mod tests {
    use super::*;

    /// `user_aligned_free(p)` (cdecl).
    const USER_ALIGNED_FREE: u32 = 0x006f_b6c0;

    /// An effect that is thrown away with its scene (Besaid's arrival, left by a load) frees a block that is in no arena of
    /// the game's heap. The port takes its size for `u32::MAX`, and makes 4 GB of fill for an address that takes no write:
    /// the process grows by all of it. Nothing is freed either way, so the tests leave such a call out.
    pub(super) fn keep_foreign_frees_small(table: &mut ffx_host::table::Table) {
        fn aligned_free(e: &mut Exec, args: &Args, next: Next) -> Ret {
            let (mem, p) = (e.mem(), args.arg(ffx_host::table::Conv::Cdecl, 0));
            let base = p.wrapping_sub(u32::from(mem.read::<u8>(p.wrapping_sub(1))));
            let heap = ffx_system::heap::USER_HEAP.get(&mem);
            if ffx_system::heap::block_size(&mem, heap + 0x18, base) == u32::MAX {
                return Ret::VOID;
            }
            next.call(e, args)
        }
        assert!(table.chain(USER_ALIGNED_FREE, Link::Rust(aligned_free)));
    }

    /// Lane B601: in a process of its own, the guard is the whole library's.
    #[test]
    fn a_job_that_writes_the_save_is_refused_while_it_is_borrowed() {
        if !crate::test_support::alone("game::tests::a_job_that_writes_the_save_is_refused_while_it_is_borrowed") {
            return;
        }
        let jobs = || {
            [
                (Job::Party([0xff; 8]), true),
                (Job::UnlockWakkaReels, true),
                (Job::Firestrike(vec![0]), true),
                (Job::SeedArena(true), true),
                (Job::Capture(vec![0]), true),
                (Job::FullSummons, true),
                (Job::WinBattle, false),
                (Job::LeaveBattle, false),
            ]
        };
        let mut g = unstarted_game();
        for (job, _) in jobs() {
            assert!(!g.enqueue(job));
            assert_ne!(g.error, crate::save_borrow::NOT_WHILE_BORROWED);
        }
        crate::save_borrow::hold_for_self_check();
        for (i, (job, writes)) in jobs().into_iter().enumerate() {
            assert!(!g.enqueue(job));
            assert_eq!(g.error == crate::save_borrow::NOT_WHILE_BORROWED, writes, "job {i}: {}", g.error);
        }
    }

    /// The frontend knows a refusal by its "err " (`RequestAnswers.IsRefusal`), so every job that is refused says it,
    /// whoever refuses it. In a process of its own: the save guard and the battle tap are the whole library's.
    #[test]
    fn every_refused_job_answers_err() {
        use ffx_battle::{actor::bridge::CHR_TOP, battle_end::bridge::END_GAME_OVER, state::bridge::STATUS};
        if !crate::test_support::alone("game::tests::every_refused_job_answers_err") {
            return;
        }
        let e = crate::test_support::test_exec(ffx_host::table::Table::new());
        // a turn menu of a battle in game over, and no self-check: no job has to wait, and none is granted
        STATUS.set(&mut e.mem(), 1);
        CHR_TOP.set(&mut e.mem(), 0x0200_0000);
        END_GAME_OVER.set(&mut e.mem(), 1);
        let (inbox, results) = (Inbox::default(), Results::default());
        let serve = dispatcher(Arc::downgrade(e.shared()), Arc::clone(&inbox), Arc::clone(&results), false);
        let ask = |jobs: Vec<Job>| {
            let asked = jobs.len();
            *inbox.lock().unwrap() = jobs;
            serve();
            // what went on to the host is refused there: its run is over
            e.shared().requests.close();
            let said = std::mem::take(&mut *results.lock().unwrap());
            assert_eq!(said.len(), asked, "{said:#?}");
            let bare: Vec<_> = said.iter().filter(|line| !line.starts_with("err ")).collect();
            assert!(bare.is_empty(), "refusals without their err: {bare:#?}");
        };
        ask(vec![
            Job::FullGauge(0, 0),
            Job::Firestrike(vec![0]),
            Job::Capture(vec![0]),
            Job::UnlockWakkaReels,
            Job::FullSummons,
            Job::SeedArena(true),
            Job::WinBattle,
            Job::LoseBattle,
            Job::LeaveBattle,
            Job::Request(Request::Battle { field: 3, group: 0, formation: 0 }),
        ]);
        assert!(crate::battle_sync::arm(0));
        ask(vec![Job::Request(Request::DevSave(7))]);
        crate::save_borrow::hold_for_self_check();
        ask(vec![Job::Party([0xff; 8]), Job::UnlockWakkaReels]);
    }

    /// A game without a host (nothing started): `set_speed` then only stores the request and publishes it to a movie's
    /// cap and the mix's stretch.
    pub(crate) fn unstarted_game() -> Game {
        Game {
            bridge: Arc::new(Bridge::default()),
            shared: Arc::default(),
            outcome: Arc::default(),
            thread: None,
            started: Instant::now(),
            boot_speed: Arc::new(Mutex::new(1.0)),
            error: String::new(),
            held: Vec::new(),
            texanim: Vec::new(),
            char_texanim: Vec::new(),
            layer_state: Vec::new(),
            dream: Vec::new(),
            shatter: Vec::new(),
            entry: Vec::new(),
            parts: Vec::new(),
            vfx_actors: Vec::new(),
            mesh_matrices: Vec::new(),
            actor_hsv: Vec::new(),
            atel_workers: Vec::new(),
            shop: Vec::new(),
            arena: Vec::new(),
            equipment: Vec::new(),
            map_fog: crate::abi::map::MapFogCache::default(),
            items: Vec::new(),
            status_page: Vec::new(),
            overdrive_menu: Vec::new(),
            mix_table: Vec::new(),
            mix_events: Vec::new(),
            mix_inventory: Vec::new(),
            fx: Vec::new(),
            fx_topologies: Arc::default(),
            cloth: Vec::new(),
            snapshots: None,
            inbox: Arc::default(),
            boundary: Arc::default(),
            results: Arc::default(),
            dev_battle_win: false,
            dev_eval: false,
        }
    }

    /// Lane B318 (speed-16x): the game takes ×0.25 to ×16. The clamp is the host clock's own range
    /// (`ffx_host::clock::SPEEDS`, raised to 16 by the carried patch
    /// `docs/upstream/ffx-host-clock-speed-16.patch`; without that patch this stops at 8), so ×16 is kept and anything
    /// above comes back as ×16.
    #[test]
    fn set_speed_keeps_16_and_clamps_what_is_above_it() {
        static SPEED: Mutex<()> = Mutex::new(());
        let _turn = SPEED.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
        assert_eq!(*ffx_host::clock::SPEEDS.end(), 16.0, "the carried patch ffx-host-clock-speed-16 is missing");
        let mut g = unstarted_game();
        assert_eq!(g.set_speed(16.0), 16.0);
        assert_eq!(*g.boot_speed.lock().unwrap_or_else(std::sync::PoisonError::into_inner), 16.0);
        assert_eq!(g.speed(), 16.0, "the menu steps from what was asked");
        assert_eq!(g.set_speed(20.0), 16.0);
        assert_eq!(g.set_speed(12.0), 12.0);
        assert_eq!(g.set_speed(0.5), 0.5);
        assert_eq!(g.set_speed(0.1), 0.25);
        assert_eq!(g.set_speed(f64::NAN), 1.0);
        assert_eq!(g.set_speed(f64::INFINITY), 16.0);
        // what a movie's cap and the mix's stretch follow is the request asked for
        let _ = g.set_speed(12.0);
        assert_eq!(crate::media::requested_speed(), 12.0);
        assert_eq!(crate::stretch::requested(), 12.0);
        let _ = g.set_speed(1.0);
    }

    #[test]
    fn stop_times_out_and_consumes_a_handle_with_a_stuck_thread() {
        let (release, stuck) = std::sync::mpsc::channel::<()>();
        let thread = thread::spawn(move || {
            let _ = stuck.recv();
        });
        let bridge = Arc::new(Bridge::default());
        let g = Box::new(Game {
            bridge: Arc::clone(&bridge),
            shared: Arc::default(),
            outcome: Arc::default(),
            thread: Some(thread),
            started: Instant::now(),
            boot_speed: Arc::new(Mutex::new(1.0)),
            error: String::new(),
            held: Vec::new(),
            texanim: Vec::new(),
            char_texanim: Vec::new(),
            layer_state: Vec::new(),
            dream: Vec::new(),
            shatter: Vec::new(),
            entry: Vec::new(),
            parts: Vec::new(),
            vfx_actors: Vec::new(),
            mesh_matrices: Vec::new(),
            actor_hsv: Vec::new(),
            atel_workers: Vec::new(),
            shop: Vec::new(),
            arena: Vec::new(),
            equipment: Vec::new(),
            map_fog: crate::abi::map::MapFogCache::default(),
            items: Vec::new(),
            status_page: Vec::new(),
            overdrive_menu: Vec::new(),
            mix_table: Vec::new(),
            mix_events: Vec::new(),
            mix_inventory: Vec::new(),
            fx: Vec::new(),
            fx_topologies: Arc::default(),
            cloth: Vec::new(),
            snapshots: None,
            inbox: Arc::default(),
            boundary: Arc::default(),
            results: Arc::default(),
            dev_battle_win: false,
            dev_eval: false,
        });
        // Release even if a regression blocks stop indefinitely, so the test fails instead of hanging.
        let watchdog = thread::spawn(move || {
            thread::sleep(Duration::from_millis(500));
            drop(release);
        });
        let ptr = Box::into_raw(g);
        let start = Instant::now();
        let result = unsafe { crate::abi::ffxu_stop(ptr, 0.02) };
        let elapsed = start.elapsed();
        let references = Arc::strong_count(&bridge);
        watchdog.join().unwrap();
        assert_eq!(result, -1);
        assert_eq!(references, 1);
        assert!(
            elapsed < Duration::from_millis(250),
            "stop took {elapsed:?}"
        );
    }

    #[test]
    fn dev_battle_win_permission_is_one_shot_and_off_by_default() {
        // Review B310: nothing enabled means refused; an enable is spent by the next start and never carries over.
        assert!(!take_dev_battle_win(), "fail-closed by default");
        enable_dev_battle_win();
        assert!(take_dev_battle_win(), "the start after an enable is allowed");
        assert!(!take_dev_battle_win(), "a later start without its own enable is refused");
    }

    #[test]
    fn dev_eval_permission_is_one_shot_and_off_by_default() {
        assert!(!take_dev_eval(), "fail-closed by default");
        enable_dev_eval();
        assert!(take_dev_eval(), "the start after an enable is allowed");
        assert!(!take_dev_eval(), "a later start without its own enable is refused");
    }

    /// Lane B545: a job for the parked frame gets its park only where the game thread parks next
    /// with no step asked; a running game, a step or a stopping one makes it a boundary job.
    #[test]
    fn a_park_job_gets_a_park_only_where_the_game_parks_next() {
        let mut state = ParkState::default();
        assert!(!ParkState::parks_next(&state), "running: a boundary job");
        state.requested = true;
        assert!(ParkState::parks_next(&state), "the next boundary parks");
        state.steps = 3;
        assert!(!ParkState::parks_next(&state), "a step was asked: its updates run it");
        state.steps = 0;
        state.stopping = true;
        assert!(!ParkState::parks_next(&state), "stopping");
    }

    #[test]
    fn an_outcome_is_taken_only_when_it_fits_the_callers_buffer() {
        let mut pending = std::collections::VecDeque::new();
        assert_eq!(take_if_fits(&mut pending, 1024), "");
        pending.push_back("eval write: 4 bytes @0x00401000 old=00000000 new=01020304".into());
        // A short buffer gets the text's length and asks again: the outcome must still be there.
        let short = take_if_fits(&mut pending, 8);
        assert_eq!(short, "eval write: 4 bytes @0x00401000 old=00000000 new=01020304");
        assert_eq!(pending.len(), 1, "not taken through a short buffer");
        let exact = take_if_fits(&mut pending, short.len()); // no room for the terminator
        assert_eq!(pending.len(), 1, "still there: one byte short");
        assert_eq!(take_if_fits(&mut pending, short.len() + 1), exact);
        assert!(pending.is_empty(), "taken once");
        assert_eq!(take_if_fits(&mut pending, 4096), "");
        // A long write shows its first bytes, then how many more there are.
        assert_eq!(eval_hex(&[0xabu8; EVAL_HEX_SHOWN + 5]), format!("{}..(5 more)", "ab".repeat(EVAL_HEX_SHOWN)));
        assert_eq!(eval_hex(&[1, 2, 3, 4]), "01020304");
    }

    #[test]
    fn eval_rebase_only_allows_the_game_image() {
        assert_eq!(eval_rebase(ffx_bridge::IMAGE_BASE), Some(ffx_bridge::IMAGE_BASE));
        assert_eq!(eval_rebase(0x4400_0000), Some(0x4400_0000));
        assert_eq!(eval_rebase(0x003f_ffff), None);
        assert_eq!(eval_rebase(0), None);
    }

    #[test]
    fn eval_read_and_write_are_whole_or_refused() {
        let arena = ffx_host::arena::Arena::new().expect("an arena");
        let mut out = [0u8; 4];
        // Nothing is mapped: a read is refused whole (never zeros for missing bytes) and writes nothing.
        let refused = eval_read_arena(&arena, true, 0x0040_1000, &mut out).unwrap_err();
        assert!(refused.contains("not mapped"), "{refused}");
        let refused = eval_write_arena(&arena, true, 0x0040_1000, &[1, 2, 3, 4]).unwrap_err();
        assert!(refused.starts_with("eval write refused"), "{refused}");

        arena.map(0x0040_1000, 0x1000, "eval-test").expect("one page");
        let line = eval_write_arena(&arena, true, 0x0040_1000, &[1, 2, 3, 4]).expect("a mapped write");
        assert_eq!(line, "eval write: 4 bytes @0x00401000 old=00000000 new=01020304");
        assert_eq!(eval_read_arena(&arena, true, 0x0040_1000, &mut out), Ok(4));
        assert_eq!(out, [1, 2, 3, 4]);
        let again = eval_write_arena(&arena, true, 0x0040_1002, &[9, 9]).expect("a mapped write");
        assert!(again.ends_with("old=0304 new=0909"), "{again}");

        // A range that runs off the mapped page is refused whole, on both sides.
        out.fill(0xff);
        assert!(eval_read_arena(&arena, true, 0x0040_1ffe, &mut out).is_err());
        assert_eq!(out, [0xff; 4], "a refused read leaves the caller's buffer alone");
        assert!(eval_write_arena(&arena, true, 0x0040_1ffe, &[7, 7, 7, 7]).is_err());
        assert_eq!(eval_read_arena(&arena, true, 0x0040_1ffe, &mut out[..2]), Ok(2));
        assert_eq!(out[..2], [0, 0], "the refused write wrote nothing");

        // The gates: no dev eval, too long, outside the image, an empty write.
        assert!(eval_read_arena(&arena, false, 0x0040_1000, &mut out).unwrap_err().contains("development builds"));
        assert!(eval_write_arena(&arena, false, 0x0040_1000, &[1]).is_err());
        assert!(eval_read_arena(&arena, true, 0x0040_1000, &mut [0u8; EVAL_MAX_BYTES + 1]).is_err());
        assert!(eval_write_arena(&arena, true, 0x0040_1000, &[0u8; EVAL_MAX_BYTES + 1]).is_err());
        assert!(eval_write_arena(&arena, true, 0x0040_1000, &[]).is_err());
        assert!(eval_read_arena(&arena, true, 0x003f_ffff, &mut out).unwrap_err().contains("outside the game image"));
        assert!(eval_write_arena(&arena, true, 0, &[1]).unwrap_err().contains("outside the game image"));
    }

    #[test]
    fn request_battle_win_refused_unless_dev_enabled() {
        let (release, hold) = std::sync::mpsc::channel::<()>();
        let thread = thread::spawn(move || {
            let _ = hold.recv();
        });
        let mut g = Game {
            bridge: Arc::new(Bridge::default()),
            shared: Arc::default(),
            outcome: Arc::default(),
            thread: Some(thread),
            started: Instant::now(),
            boot_speed: Arc::new(Mutex::new(1.0)),
            error: String::new(),
            held: Vec::new(),
            texanim: Vec::new(),
            char_texanim: Vec::new(),
            layer_state: Vec::new(),
            dream: Vec::new(),
            shatter: Vec::new(),
            entry: Vec::new(),
            parts: Vec::new(),
            vfx_actors: Vec::new(),
            mesh_matrices: Vec::new(),
            actor_hsv: Vec::new(),
            atel_workers: Vec::new(),
            shop: Vec::new(),
            arena: Vec::new(),
            equipment: Vec::new(),
            map_fog: crate::abi::map::MapFogCache::default(),
            items: Vec::new(),
            status_page: Vec::new(),
            overdrive_menu: Vec::new(),
            mix_table: Vec::new(),
            mix_events: Vec::new(),
            mix_inventory: Vec::new(),
            fx: Vec::new(),
            fx_topologies: Arc::default(),
            cloth: Vec::new(),
            snapshots: None,
            inbox: Arc::default(),
            boundary: Arc::default(),
            results: Arc::default(),
            dev_battle_win: false,
            dev_eval: false,
        };
        assert!(!g.request_battle_win(), "refused when dev_battle_win is false");
        assert!(g.error.contains("development builds only"), "{}", g.error);
        assert!(g.inbox.lock().unwrap().is_empty(), "nothing queued when refused");

        // With dev_battle_win enabled, request_battle_win clears the dev gate and
        // reaches enqueue (which reports not-running on this synthetic Game without Shared).
        g.dev_battle_win = true;
        g.error.clear();
        assert!(!g.request_battle_win());
        assert!(
            !g.error.contains("development builds only"),
            "dev build must pass the dev gate: {}",
            g.error
        );
        assert!(!g.error.is_empty(), "enqueue reported why it could not queue");

        drop(release);
        if let Some(t) = g.thread.take() {
            let _ = t.join();
        }
    }

    #[test]
    fn a_game_error_outranks_an_older_rejected_request() {
        let rejected = "developer save must be 1..110";
        assert_eq!(last_error_of("", None), "");
        assert_eq!(last_error_of(rejected, None), rejected);
        assert_eq!(last_error_of(rejected, Some("returned")), rejected);
        assert_eq!(last_error_of(rejected, Some("milestone: exit(0x0)")), rejected);
        assert_eq!(
            last_error_of(rejected, Some("milestone: stopped by the Unity frontend")),
            rejected
        );
        assert_eq!(last_error_of(rejected, Some("error: boom")), "error: boom");
        assert_eq!(last_error_of("", Some("boot: no image")), "boot: no image");
        assert_eq!(
            last_error_of("", Some("error: the game thread panicked")),
            "error: the game thread panicked"
        );
    }

    /// The owner's silent stops (build 010/011, Besaid): a failed main thread
    /// or a hang is `run_entry`'s `Ok(stop)`, without an `error:` prefix, and
    /// was dropped. It is the reason now.
    #[test]
    fn a_failed_thread_or_a_hang_is_the_reason() {
        let fault = Stop::Failed("unmapped read at 0x10 on thread 0x1".into(), 0x0082_a5e0);
        let hang = Stop::Failed("hang: the main thread entered no frame boundary".into(), 0);
        for stop in [fault, hang, Stop::Budget(0x0040_1000), Stop::ThreadExit(1)] {
            let text = stop.to_string();
            assert_eq!(last_error_of("older", Some(&text)), text);
        }
        let normal = [Stop::Returned, Stop::Milestone("exit(0x0)".into())];
        for stop in normal {
            assert_eq!(last_error_of("older", Some(&stop.to_string())), "older");
        }
    }

    #[test]
    fn the_end_report_keeps_the_last_notes() {
        let notes: Vec<String> = (0..10).map(|i| format!("note {i}")).collect();
        let report = ended_report("time budget used up at 0x00401000", &notes);
        assert!(report.starts_with("ffx: the game thread ended: time budget used up"));
        assert!(!report.contains("note 3\n") && !report.ends_with("note 3"));
        assert!(report.contains("host note: note 4") && report.ends_with("host note: note 9"));
        assert_eq!(ended_report("returned", &[]), "ffx: the game thread ended: returned");
    }

    #[test]
    fn protects_existing_non_sandbox_documents_and_reuses_marked_sandbox() {
        let root = Path::new(env!("CARGO_MANIFEST_DIR"))
            .parent()
            .unwrap()
            .parent()
            .unwrap();
        let scratch = root
            .join(".scratch/native")
            .join(format!("documents-test-{}", std::process::id()));
        let game = scratch.join("game");
        let existing = scratch.join("existing");
        let fresh = scratch.join("fresh");
        std::fs::create_dir_all(&game).unwrap();
        std::fs::create_dir_all(&existing).unwrap();
        std::fs::write(existing.join("old-save"), b"never touch").unwrap();
        let result = prepare_documents(&game, &existing);
        let untouched = std::fs::read(existing.join("old-save")).unwrap();
        let first = prepare_documents(&game, &fresh);
        std::fs::write(fresh.join("test-save"), b"test").unwrap();
        let second = prepare_documents(&game, &fresh);
        std::fs::remove_dir_all(scratch).unwrap();
        assert!(result.is_err());
        assert_eq!(untouched, b"never touch");
        assert!(first.is_ok() && second.is_ok());
    }
}
