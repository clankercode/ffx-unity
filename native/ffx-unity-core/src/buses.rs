// SPDX-License-Identifier: MIT OR Apache-2.0

//! The game's mix one bus at a time (lane B24, `docs/lanes/briefs/B24-audio-buses.md`): the music and the room's
//! ambience play in real time while the voices, the sound effects and a movie's stream follow the game's speed, each
//! through its own time-stretch.
//!
//! ffx-rust's mixer (with FFXU's carried patch `docs/upstream/ffx-sound-mix-buses.patch`) mixes one buffer per bus,
//! as many frames for each as [`BusMix::plan`] asks: a whole game block (1,600 frames, 33.3 ms of game time) for the
//! buses that follow the game, and for a real-time bus as many frames as the block will put out at the game's speed
//! (`1,600 / rate`, the fraction carried to the next block). So a real-time bus advances one frame for every frame
//! played, whatever the game's speed: the music keeps its tempo and its pitch, and nothing ever stretches it.
//!
//! Each bus is a [`Lane`]: what it mixed, through its own stretch when it follows the game, waits in the lane's queue
//! until the block's output is summed. A block puts out what every lane has ready (the fewest frames of any): the
//! stretches hand out a period more or less than the nominal count from one block to the next, and a lane's surplus
//! waits for the next block. Real-time buses mix [`RESERVE`] frames ahead while the others are stretched, so they never
//! run short. Lanes that hold a surplus for long are trimmed a little faster (at most [`TRIM_LIMIT`], far below what an
//! ear hears as tempo), so the stretched buses stay lined up with one another within a period.
//!
//! A stretched lane that goes silent (its input, what its stretch holds and its queue all zero) drops its state and
//! costs nothing until sound comes back; it starts again behind as many frames of silence as another lane's stretch
//! holds, so it lines up with that lane. Nothing is reset while a lane has sound: a one-shot starting on a bus that
//! plays already goes through the same stretch (ffx-wasm's rule: a reset would cut the tails).
//!
//! At 1× (and with the stretch off) every lane passes its block on as it is and the output is the sum of the buses:
//! within float rounding the mix ffx-rust's single buffer gives (the carried patch's test). Back from a speed to 1×,
//! each stretch hands what it holds back (cross-faded, [`crate::stretch::TimeStretch::flush`]); a lane's surplus then
//! waits until the lane is silent, when it is dropped (silence only), and the bus is exact again.
//!
//! Nothing allocates per block: every buffer is reserved at [`BusMix::new`].

use std::sync::atomic::{AtomicBool, Ordering};

use crate::stretch::{BYPASS_WITHIN, MAX_PERIOD, RATES, TimeStretch, Wsola};

/// Buses (`ffx_sound::mixer::Bus`, in its order).
pub const COUNT: usize = 5;
pub const MUSIC: usize = 0;
pub const AMBIENCE: usize = 1;
pub const VOICE: usize = 2;
pub const EFFECTS: usize = 3;
pub const MOVIE: usize = 4;
/// Per-bus pause bitmasks (lane B356): bit `b` holds bus `b` in place.
#[cfg(test)]
pub const VOICE_MASK: u32 = 1 << VOICE;
#[cfg(test)]
pub const EFFECTS_MASK: u32 = 1 << EFFECTS;
#[cfg(test)]
pub const MOVIE_MASK: u32 = 1 << MOVIE;
#[cfg(test)]
pub const NON_MUSIC_MASK: u32 = VOICE_MASK | EFFECTS_MASK | MOVIE_MASK;
pub const ALL_MASK: u32 = (1 << COUNT) - 1;
/// The buses' names, for logs and the state.
pub const NAMES: [&str; COUNT] = ["music", "ambience", "voice", "effects", "movie"];
/// Lane B470 (audio-volumes): the player's level that scales each bus, by `media::LEVEL_COMMANDS` kind (1 Music,
/// 2 Voice, 3 Sound effects), applied in FFXU's own mix ([`crate::platform::AudioQueue::set_level`]), which runs while
/// the game is held (the Esc menu, Settings). The ambience is the sound effects' looping `loop` events, so the Sound
/// effects level; the movie's stream follows only Master, as the game's own settings have it (the Movies slider is a
/// replacement movie's). `docs/dev-tools.md` "Volume sliders and buses" has the table.
pub const LEVEL_OF_BUS: [Option<usize>; COUNT] = [Some(1), Some(3), Some(2), Some(3), None];

/// A game block: the frames a bus that follows the game mixes per block.
pub const BLOCK: usize = 1_600;
/// Frames a real-time bus keeps mixed ahead while the others are stretched (13.3 ms): a stretch puts out up to about a
/// period more than the nominal count in one block, and the real-time bus must have them (it would gap otherwise).
pub const RESERVE: usize = MAX_PERIOD;
/// The most a lane's rate is trimmed to line it up with the others (a fraction of the rate).
pub const TRIM_LIMIT: f64 = 0.03;
/// The difference from the other lanes' mean lag (game frames, smoothed) that takes a lane's trim to its limit.
const TRIM_FRAMES: f64 = 2.0 * MAX_PERIOD as f64;
/// The smoothing of a lane's lag (per block).
const TRIM_SMOOTH: f64 = 0.2;
/// The silence a lane starts behind when no other lane's stretch runs: what a stretch holds before its first splice.
const PRIME: usize = 2 * MAX_PERIOD + 8;
/// The most silence a lane starts behind (to line up with another lane's lag).
const PRIME_MAX: usize = 2 * PRIME;
/// The largest block a lane takes: the slowest rate's real-time block and its reserve, or a game block.
const MAX_BLOCK: usize = 4 * BLOCK + 2 * RESERVE;
/// The most frames a lane's queue holds: a flush (what the stretch holds and a block), a surplus, and a slow block.
const QUEUE: usize = 3 * MAX_BLOCK + 4 * MAX_PERIOD;
/// Below this RMS a lane's block counts as no sound (for the checks; the idle test is exact zero).
const AUDIBLE: f32 = 1e-5;
/// Blocks of sound in with nothing out before a lane counts as gone silent (the stretch's start holds 27 ms back, a
/// prime and a slow first splice a little more).
const SILENT_BLOCKS: u32 = 4;

static ENABLED: AtomicBool = AtomicBool::new(true);
/// Music and ambience in real time (the default) or at the game's speed: the settings' "Music speed" and "Ambience
/// speed".
static REALTIME: [AtomicBool; 2] = [AtomicBool::new(true), AtomicBool::new(true)];

/// The mix one bus at a time (the default), or one summed mix stretched as a whole (B18 slice 2: the A/B baseline
/// and a way back).
pub fn set_enabled(on: bool) {
    ENABLED.store(on, Ordering::Release);
}

/// Whether the mix goes one bus at a time.
#[must_use]
pub fn enabled() -> bool {
    ENABLED.load(Ordering::Acquire)
}

/// Puts the music ([`MUSIC`]) or the ambience ([`AMBIENCE`]) in real time (`true`) or at the game's speed. Returns
/// false for another bus (the voices, the effects and a movie always follow the game).
pub fn set_realtime(bus: usize, on: bool) -> bool {
    match bus {
        MUSIC | AMBIENCE => {
            REALTIME[bus].store(on, Ordering::Release);
            true
        }
        _ => false,
    }
}

/// Whether `bus` plays in real time.
#[must_use]
pub fn realtime(bus: usize) -> bool {
    match bus {
        MUSIC | AMBIENCE => REALTIME[bus].load(Ordering::Acquire),
        _ => false,
    }
}

/// A test capture of the buses (`--audio-bus-dump`, [`crate::buses::dump::start`]): each bus's input and the summed output as raw
/// interleaved stereo f32 at 48 kHz, one file each, for the pitch and tempo checks on what was really mixed. The feeder
/// copies into buffers reserved up front (never waiting: a busy writer loses the block, counted); a thread writes them.
pub mod dump {
    use std::io::Write as _;
    use std::sync::Mutex;
    use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};

    /// The buffers the feeder fills: one per bus and one for the output.
    struct Pending {
        bufs: [Vec<f32>; super::COUNT + 1],
        left: u64,
    }

    static ON: AtomicBool = AtomicBool::new(false);
    static PENDING: Mutex<Option<Pending>> = Mutex::new(None);
    static LOST: AtomicU64 = AtomicU64::new(0);

    /// Frames a buffer holds between two writes (2 s; the writer comes every 250 ms).
    const ROOM: usize = 96_000;

    /// Starts capturing `seconds` of the mix into `dir` (`<bus>.f32` and `out.f32`). Test use only.
    ///
    /// # Errors
    /// The folder or a file can't be made.
    pub fn start(dir: &std::path::Path, seconds: f64) -> std::io::Result<()> {
        std::fs::create_dir_all(dir)?;
        let mut files = Vec::new();
        for name in super::NAMES.iter().chain(std::iter::once(&"out")) {
            files.push(std::fs::File::create(dir.join(format!("{name}.f32")))?);
        }
        #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // a test's few seconds
        let left = (seconds.clamp(0.0, 120.0) * 48_000.0) as u64;
        if let Ok(mut p) = PENDING.lock() {
            *p = Some(Pending { bufs: std::array::from_fn(|_| Vec::with_capacity(2 * ROOM)), left });
        }
        ON.store(true, Ordering::Release);
        std::thread::Builder::new().name("ffxu-bus-dump".into()).spawn(move || {
            let mut spare: [Vec<f32>; super::COUNT + 1] = std::array::from_fn(|_| Vec::with_capacity(2 * ROOM));
            loop {
                std::thread::sleep(std::time::Duration::from_millis(250));
                let done = {
                    let Ok(mut g) = PENDING.lock() else { return };
                    let Some(p) = g.as_mut() else { return };
                    for (a, b) in p.bufs.iter_mut().zip(spare.iter_mut()) {
                        std::mem::swap(a, b);
                    }
                    p.left == 0
                };
                for (f, b) in files.iter_mut().zip(spare.iter_mut()) {
                    let bytes: Vec<u8> = b.iter().flat_map(|x| x.to_le_bytes()).collect();
                    let _ = f.write_all(&bytes);
                    b.clear();
                }
                if done {
                    ON.store(false, Ordering::Release);
                    ffx_host::log::note(&format!(
                        "ffxu: bus dump done ({} blocks lost)",
                        LOST.load(Ordering::Relaxed)
                    ));
                    return;
                }
            }
        })?;
        Ok(())
    }

    /// One block: each bus's input and the output (on the feeder's thread; never waits).
    pub(super) fn note(buses: &[Vec<f32>; super::COUNT], out: &[f32]) {
        if !ON.load(Ordering::Acquire) {
            return;
        }
        let Ok(mut g) = PENDING.try_lock() else {
            LOST.fetch_add(1, Ordering::Relaxed);
            return;
        };
        let Some(p) = g.as_mut() else { return };
        if p.left == 0 {
            return;
        }
        let room = p.bufs.iter().all(|b| b.capacity() - b.len() >= 2 * (super::MAX_BLOCK + super::RESERVE) + out.len());
        if !room {
            LOST.fetch_add(1, Ordering::Relaxed);
            return;
        }
        for (b, x) in p.bufs.iter_mut().zip(buses.iter().map(Vec::as_slice).chain(std::iter::once(out))) {
            b.extend_from_slice(x);
        }
        p.left = p.left.saturating_sub(out.len() as u64 / 2);
    }

    /// One block of the whole mix (B18 slice 2's way, the A/B baseline): the mix as it came in goes to `effects.f32`
    /// (the other buses stay empty), the stretched block to `out.f32`.
    pub fn note_whole(mix: &[f32], out: &[f32]) {
        if !ON.load(Ordering::Acquire) {
            return;
        }
        let Ok(mut g) = PENDING.try_lock() else {
            LOST.fetch_add(1, Ordering::Relaxed);
            return;
        };
        let Some(p) = g.as_mut() else { return };
        if p.left == 0 {
            return;
        }
        let [.., effects, _movie, whole] = &mut p.bufs;
        if effects.capacity() - effects.len() < mix.len() || whole.capacity() - whole.len() < out.len() {
            LOST.fetch_add(1, Ordering::Relaxed);
            return;
        }
        effects.extend_from_slice(mix);
        whole.extend_from_slice(out);
        p.left = p.left.saturating_sub(out.len() as u64 / 2);
    }
}

/// One bus on its way to the output.
struct Lane {
    stretch: Box<dyn TimeStretch>,
    /// The stretch holds input (it ran at a speed other than 1× and hasn't handed it back).
    stretching: bool,
    /// Output frames waiting to be summed (interleaved stereo).
    queue: Vec<f32>,
    /// Silent with nothing held: no state, nothing to do.
    idle: bool,
    /// Input frames of exact silence in a row.
    zero_run: usize,
    /// The lane's lag after a block (smoothed, game frames: [`Lane::lag`]), for its trim.
    lag_avg: f64,
    /// Plays in real time (as planned for the block).
    realtime: bool,
    /// Frames mixed and put out since the start.
    mixed: u64,
    emitted: u64,
    /// The RMS of the last block in and out.
    level_in: f32,
    level_out: f32,
    /// Blocks in a row with sound in and none out, and the most there were.
    quiet_run: u32,
    worst_quiet: u32,
    /// Frames dropped because the queue was full.
    dropped: u64,
}

impl Lane {
    fn new() -> Self {
        let mut queue = Vec::new();
        queue.reserve_exact(2 * QUEUE);
        Self {
            stretch: Box::new(Wsola::new(MAX_BLOCK + PRIME_MAX)),
            stretching: false,
            queue,
            idle: true,
            zero_run: 0,
            lag_avg: 0.0,
            realtime: false,
            mixed: 0,
            emitted: 0,
            level_in: 0.0,
            level_out: 0.0,
            quiet_run: 0,
            worst_quiet: 0,
            dropped: 0,
        }
    }

    fn frames(&self) -> usize {
        self.queue.len() / 2
    }

    /// Drops everything held (the counters stay).
    fn clear(&mut self) {
        self.stretch.reset();
        self.stretching = false;
        self.queue.clear();
        self.idle = true;
        self.zero_run = 0;
        self.lag_avg = 0.0;
        self.quiet_run = 0;
    }

    /// The game's frames between this lane's mix and its output: what its stretch holds and its queue (at `rate`).
    #[allow(clippy::cast_precision_loss)] // frames
    fn lag(&self, rate: f64) -> f64 {
        let held = if self.stretching { self.stretch.held_frames() } else { 0 };
        held as f64 + self.frames() as f64 * rate
    }

    /// Whether everything the lane holds is silence (its input for longer than its stretch holds, its queue).
    fn silent(&self) -> bool {
        self.zero_run >= self.stretch.held_frames() + 8 && self.queue.iter().all(|&x| x == 0.0)
    }
}

/// The buses' state (diagnostics).
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct LaneStats {
    /// Plays in real time.
    pub realtime: bool,
    /// Silent with nothing held.
    pub idle: bool,
    /// Frames mixed and put out since the start.
    pub mixed: u64,
    pub emitted: u64,
    /// Frames waiting in the lane's queue, and held by its stretch.
    pub queued: usize,
    pub held: usize,
    /// The RMS of the last block in and out.
    pub level_in: f32,
    pub level_out: f32,
    /// The most blocks in a row with sound in and none out (a bus gone silent while it has sound).
    pub worst_quiet: u32,
    /// Frames dropped because the lane's queue was full.
    pub dropped: u64,
    /// The game's frames between its mix and its output (what its stretch holds and its queue).
    pub lag: f64,
}

/// The mix's buses on their way to the output (see the module documentation).
pub struct BusMix {
    lanes: [Lane; COUNT],
    /// The last block's output (interleaved stereo), reused.
    pub out: Vec<f32>,
    /// The last block's per-bus output (interleaved stereo), reused (lane B356).
    pub bus_out: [Vec<f32>; COUNT],
    /// The fraction of a frame the nominal counts carried.
    carry: f64,
    /// The frames planned for each bus, the rate and the nominal output of the planned block.
    planned: [usize; COUNT],
    rate: f64,
    /// The output the planned block was expected to give ([`BusMix::expected`]).
    expect: usize,
    /// The per-bus pause mask active for the planned block (lane B356).
    paused_mask: u32,
    /// Optional signed per-bus frame delta (`ref_q - ring_queued[b]`) applied to the actual emitted count `e`
    /// when bringing a bus's ring buffer back in line after a partial pause (lane B356).
    align_delta: [Option<isize>; COUNT],
    /// The last block ran at a speed other than 1×.
    engaged: bool,
    /// Silence for priming a lane.
    zeros: Vec<f32>,
    /// The 1× blocks checked against the sum of their buses (every lane empty before them), and the largest
    /// difference found: the live form of the carried patch's test.
    sum_checked: u64,
    sum_worst: f32,
}

impl std::fmt::Debug for BusMix {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("BusMix").field("rate", &self.rate).field("engaged", &self.engaged).finish_non_exhaustive()
    }
}

impl Default for BusMix {
    fn default() -> Self {
        Self::new()
    }
}

impl BusMix {
    /// Every lane idle, at 1×.
    #[must_use]
    pub fn new() -> Self {
        let mut out = Vec::new();
        out.reserve_exact(2 * QUEUE);
        let bus_out = std::array::from_fn(|_| {
            let mut v = Vec::new();
            v.reserve_exact(2 * QUEUE);
            v
        });
        Self {
            lanes: std::array::from_fn(|_| Lane::new()),
            out,
            bus_out,
            carry: 0.0,
            planned: [BLOCK; COUNT],
            rate: 1.0,
            expect: BLOCK,
            paused_mask: 0,
            align_delta: [None; COUNT],
            engaged: false,
            zeros: vec![0.0; 2 * PRIME_MAX],
            sum_checked: 0,
            sum_worst: 0.0,
        }
    }

    /// Drops what every lane holds (the queue they feed was cleared).
    pub fn reset(&mut self) {
        for l in &mut self.lanes {
            l.clear();
        }
        self.out.clear();
        for b in &mut self.bus_out {
            b.clear();
        }
        self.carry = 0.0;
        self.paused_mask = 0;
        self.align_delta = [None; COUNT];
        self.engaged = false;
    }

    /// The rate a block at `rate` runs at: 1 within [`BYPASS_WITHIN`], else clamped to [`RATES`].
    fn effective(rate: f64) -> f64 {
        if rate.is_nan() || (rate - 1.0).abs() < BYPASS_WITHIN { 1.0 } else { rate.clamp(*RATES.start(), *RATES.end()) }
    }

    /// The output a block at `rate` gives nominally (`1,600 / rate` and the fraction carried) and the carry after it.
    #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss, clippy::cast_precision_loss)] // small, >= 0
    fn nominal_at(&self, rate: f64) -> (usize, f64) {
        if rate == 1.0 {
            return (BLOCK, 0.0);
        }
        let x = BLOCK as f64 / rate + self.carry;
        let whole = x.floor();
        (whole as usize, x - whole)
    }

    /// The output the next block at `rate` (effective) will give, as best known before it is mixed: the fewest frames
    /// any unpaused lane that follows the game will have (its queue and what its stretch puts out: at a start, the block
    /// less the window it holds back; back at 1×, what it holds and the block), else the nominal count.
    #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss, clippy::cast_precision_loss)] // small, >= 0
    fn expected(&self, rate: f64, nominal: usize, paused_mask: u32) -> usize {
        let mut e: Option<usize> = None;
        for (b, l) in self.lanes.iter().enumerate() {
            if (paused_mask & (1u32 << b)) != 0 || l.realtime || l.idle {
                continue;
            }
            let next = if rate == 1.0 {
                l.frames() + if l.stretching { l.stretch.held_frames() } else { 0 } + BLOCK
            } else if l.stretching {
                l.frames() + nominal
            } else {
                l.frames() + (BLOCK.saturating_sub(l.stretch.latency_frames()) as f64 / rate) as usize
            };
            e = Some(e.map_or(next, |x| x.min(next)));
        }
        e.unwrap_or(nominal)
    }

    /// The frames each bus mixes for the next block at `rate` (the game's speed as the sound follows it): a game block
    /// for the buses that follow the game, and for a real-time bus what the block will put out, with its reserve.
    #[cfg(test)]
    pub fn plan(&mut self, rate: f64) -> [usize; COUNT] {
        self.plan_paused(rate, 0, &[0; COUNT])
    }

    /// Plans the next block with `paused_mask` (bit `b` holds bus `b` at 0 frames) and current per-bus output ring
    /// depths `ring_queued` (used to re-align unpaused buses cleanly after a partial pause ends without clicks or drift).
    pub fn plan_paused(&mut self, rate: f64, paused_mask: u32, ring_queued: &[usize; COUNT]) -> [usize; COUNT] {
        let mask = paused_mask & ALL_MASK;
        let paused = |b: usize| (mask & (1u32 << b)) != 0;
        let rate = Self::effective(rate);
        self.rate = rate;
        self.paused_mask = mask;
        self.align_delta = [None; COUNT];
        for (b, l) in self.lanes.iter_mut().enumerate() {
            if paused(b) {
                continue;
            }
            l.realtime = realtime(b) && rate != 1.0 || realtime(b) && l.realtime && l.frames() > 0;
        }
        let (nominal, _) = self.nominal_at(rate);
        let e = self.expected(rate, nominal, mask);
        self.expect = e;
        let ref_q = self
            .lanes
            .iter()
            .enumerate()
            .filter(|&(b, l)| !paused(b) && !l.realtime)
            .map(|(b, _)| ring_queued[b])
            .min()
            .or_else(|| (0..COUNT).filter(|&b| !paused(b)).map(|b| ring_queued[b]).min())
            .unwrap_or(0);
        for (b, l) in self.lanes.iter().enumerate() {
            if paused(b) {
                self.planned[b] = 0;
            } else if l.realtime || (rate == 1.0 && !l.stretching && ring_queued[b] != ref_q) {
                let reserve = if l.realtime && rate != 1.0 { RESERVE } else { 0 };
                if ring_queued[b] != ref_q {
                    let mag = isize::try_from(ring_queued[b].abs_diff(ref_q).min(MAX_BLOCK)).unwrap_or(isize::MAX);
                    let delta = if ref_q >= ring_queued[b] { mag } else { -mag };
                    let want = usize::try_from((isize::try_from(e).unwrap_or(0) + delta).max(0))
                        .unwrap_or(0)
                        .min(MAX_BLOCK);
                    self.align_delta[b] = Some(delta);
                    self.planned[b] = (want + reserve).saturating_sub(l.frames()).min(MAX_BLOCK);
                } else {
                    self.planned[b] = (e + reserve).saturating_sub(l.frames());
                }
            } else if ring_queued[b] > ref_q + nominal.max(BLOCK / 2) {
                // Stretched bus is ahead of another unpaused bus after a partial pause: hold one block so they line up.
                self.planned[b] = 0;
            } else {
                self.planned[b] = BLOCK;
            }
        }
        self.planned
    }

    /// What a push at `rate` puts out at most if the stretch starts with it (the start's check, as
    /// [`crate::stretch::Stretcher::first_push_frames`]): a whole block when running or at 1×.
    #[must_use]
    pub fn first_push_frames(&self, rate: f64) -> usize {
        let rate = Self::effective(rate);
        if self.engaged || rate == 1.0 {
            return BLOCK;
        }
        let (nominal, _) = self.nominal_at(rate);
        self.expected(rate, nominal, self.paused_mask)
    }

    /// Whether the last block ran at a speed other than 1×.
    #[must_use]
    pub fn engaged(&self) -> bool {
        self.engaged
    }

    /// The rate of the last planned block.
    #[must_use]
    pub fn rate(&self) -> f64 {
        self.rate
    }

    /// The lane whose timing stands for the game's: the movie's while it plays, else the voices', else the effects'.
    fn reference(&self) -> Option<&Lane> {
        [MOVIE, VOICE, EFFECTS].into_iter().map(|b| &self.lanes[b]).find(|l| !l.idle && !l.realtime)
    }

    /// The game's frames between the mix and the output's last frame: what the reference lane's stretch holds and its
    /// queue, in frames of the game's mix (0 with no lane following the game).
    #[must_use]
    #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss, clippy::cast_precision_loss)] // small, >= 0
    pub fn lag_frames(&self) -> usize {
        self.reference().map_or(0, |l| l.lag(self.rate).round() as usize)
    }

    /// The reference lane's stretch: its delay at most, in input frames (0 bypassed).
    #[must_use]
    pub fn latency_frames(&self) -> usize {
        self.reference().filter(|l| l.stretching).map_or(0, |l| l.stretch.latency_frames())
    }

    /// The lanes' state.
    #[must_use]
    pub fn stats(&self) -> [LaneStats; COUNT] {
        std::array::from_fn(|b| {
            let l = &self.lanes[b];
            LaneStats {
                realtime: l.realtime,
                idle: l.idle,
                mixed: l.mixed,
                emitted: l.emitted,
                queued: l.frames(),
                held: if l.stretching { l.stretch.held_frames() } else { 0 },
                level_in: l.level_in,
                level_out: l.level_out,
                worst_quiet: l.worst_quiet,
                dropped: l.dropped,
                lag: l.lag(self.rate),
            }
        })
    }

    /// The 1× blocks checked against the sum of their buses, and the largest difference.
    #[must_use]
    pub fn sum_check(&self) -> (u64, f32) {
        (self.sum_checked, self.sum_worst)
    }

    /// The trims of the lanes that follow the game (a fraction of the rate): a lane further behind the game than the
    /// others' mean (more lag) goes a little faster, one less far a little slower, so they line up.
    fn trims(&self, held: &[bool; COUNT]) -> [f64; COUNT] {
        let mut sum = 0.0;
        let mut n = 0.0;
        for (b, l) in self.lanes.iter().enumerate() {
            if !held[b] && !l.realtime && !l.idle && l.stretching {
                sum += l.lag_avg;
                n += 1.0;
            }
        }
        let mean = if n > 0.0 { sum / n } else { 0.0 };
        std::array::from_fn(|b| {
            let l = &self.lanes[b];
            if n < 2.0 || held[b] || l.realtime || l.idle || !l.stretching {
                0.0
            } else {
                ((l.lag_avg - mean) / TRIM_FRAMES * TRIM_LIMIT).clamp(-TRIM_LIMIT, TRIM_LIMIT)
            }
        })
    }

    /// Takes one block mixed as [`BusMix::plan`] asked (one interleaved stereo buffer per bus, a bus's frames as
    /// planned) and sums what the lanes have ready into [`BusMix::out`] (and per-bus into [`BusMix::bus_out`]).
    #[allow(clippy::cast_precision_loss)] // levels
    pub fn push(&mut self, buses: &[Vec<f32>; COUNT]) {
        let rate = self.rate;
        let held: [bool; COUNT] = std::array::from_fn(|b| {
            (self.paused_mask & (1u32 << b)) != 0
                || (!self.lanes[b].realtime && self.planned[b] == 0 && self.lanes[b].frames() == 0)
        });
        // a 1× block with nothing held anywhere comes out as the sum of its buses: checked below
        let exact = self.paused_mask == 0
            && self.align_delta.iter().all(Option::is_none)
            && held.iter().all(|&h| !h)
            && rate == 1.0
            && self.lanes.iter().all(|l| l.frames() == 0 && !l.stretching);
        let (_, carry) = self.nominal_at(rate);
        self.carry = carry;
        let trims = self.trims(&held);
        // what a lane that starts again lines up with: another lane's lag (the game's frames it has not put out)
        #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // small, >= 0
        let prime = self
            .lanes
            .iter()
            .enumerate()
            .filter(|&(b, l)| !held[b] && !l.realtime && !l.idle && l.stretching)
            .map(|(_, l)| l.lag(rate).round() as usize)
            .max()
            .unwrap_or(PRIME)
            .min(PRIME_MAX);
        for (b, l) in self.lanes.iter_mut().enumerate() {
            if held[b] {
                continue;
            }
            let input = &buses[b];
            let frames = input.len() / 2;
            l.mixed += frames as u64;
            l.level_in = rms(input);
            if l.realtime {
                // in real time: as it is (a lane just switched from the game's speed first hands back what it holds)
                if l.stretching {
                    l.stretch.flush(input, &mut l.queue);
                    l.stretching = false;
                } else {
                    l.queue.extend_from_slice(input);
                }
                l.idle = false;
                continue;
            }
            let silent = input.iter().all(|&x| x == 0.0);
            l.zero_run = if silent { l.zero_run + frames } else { 0 };
            if l.idle {
                if silent {
                    continue;
                }
                l.idle = false;
                if rate != 1.0 {
                    // behind the silence another lane's stretch holds, so the two line up
                    l.stretch.reset();
                    l.stretch.process(&self.zeros[..2 * prime], rate, &mut l.queue);
                    l.stretching = true;
                }
            }
            if rate == 1.0 {
                if l.stretching {
                    l.stretch.flush(input, &mut l.queue);
                    l.stretching = false;
                } else {
                    l.queue.extend_from_slice(input);
                }
            } else {
                l.stretch.process(input, rate * (1.0 + trims[b]), &mut l.queue);
                l.stretching = true;
            }
            if silent && l.silent() {
                l.clear();
            }
        }
        // a lane far ahead of the others (it can't be, short of a fault) loses its oldest frames rather than grow
        for (b, l) in self.lanes.iter_mut().enumerate() {
            if held[b] {
                continue;
            }
            let over = l.frames().saturating_sub(QUEUE - MAX_BLOCK);
            if over > 0 {
                l.queue.drain(..2 * over);
                l.dropped += over as u64;
            }
        }
        // the block puts out what every lane that follows the game has ready (with none, the planned count: the game's
        // time, so a real-time lane's reserve stays a reserve), and never more than a real-time lane has
        let fewest = |realtime: bool| {
            self.lanes
                .iter()
                .enumerate()
                .filter(|&(b, l)| !held[b] && self.align_delta[b].is_none() && !l.idle && l.realtime == realtime)
                .map(|(_, l)| l.frames())
                .min()
        };
        let e = fewest(false).unwrap_or(self.expect);
        let e = fewest(true).map_or(e, |r| e.min(r));
        self.out.clear();
        self.out.resize(2 * e, 0.0);
        for (b, l) in self.lanes.iter_mut().enumerate() {
            self.bus_out[b].clear();
            if held[b] {
                l.level_out = 0.0;
                continue;
            }
            let eb = self.align_delta[b].map_or(e, |d| {
                let want = usize::try_from((isize::try_from(e).unwrap_or(0) + d).max(0)).unwrap_or(0);
                if l.idle { want.min(MAX_BLOCK) } else { want.min(l.frames()) }
            });
            if l.idle {
                self.bus_out[b].resize(2 * eb, 0.0);
                l.level_out = 0.0;
                l.emitted += eb as u64;
                continue;
            }
            self.bus_out[b].extend_from_slice(&l.queue[..2 * eb]);
            for (o, x) in self.out.iter_mut().zip(&l.queue[..2 * eb.min(e)]) {
                *o += x;
            }
            l.level_out = rms(&l.queue[..2 * eb]);
            l.queue.drain(..2 * eb);
            l.emitted += eb as u64;
            if l.stretching {
                let lag = l.lag(rate);
                l.lag_avg += (lag - l.lag_avg) * TRIM_SMOOTH;
            } else {
                l.lag_avg = 0.0;
            }
            if rate == 1.0 && !l.stretching && !l.realtime && l.zero_run >= l.frames() && l.frames() > 0 {
                // back at 1× a lane's surplus waits; once it is silence (the input has been for longer) it goes
                if l.queue.iter().all(|&x| x == 0.0) {
                    l.queue.clear();
                }
            }
        }
        dump::note(buses, &self.out);
        if exact && buses.iter().all(|b| b.len() == self.out.len()) {
            let mut worst = 0.0f32;
            for (i, o) in self.out.iter().enumerate() {
                let sum: f32 = buses.iter().map(|b| b[i]).sum();
                worst = worst.max((o - sum).abs());
            }
            self.sum_checked += 1;
            self.sum_worst = self.sum_worst.max(worst);
        }
        if rate == 1.0 {
            // back at 1×, a real-time lane's reserve goes with the next plan (it mixes that much less)
            for (b, l) in self.lanes.iter_mut().enumerate() {
                if !held[b] && l.realtime && l.frames() == 0 {
                    l.realtime = false;
                }
            }
        }
        for (b, l) in self.lanes.iter_mut().enumerate() {
            if held[b] {
                continue;
            }
            if l.level_in > AUDIBLE && l.level_out <= AUDIBLE {
                l.quiet_run += 1;
                l.worst_quiet = l.worst_quiet.max(l.quiet_run.saturating_sub(SILENT_BLOCKS));
            } else if l.level_out > AUDIBLE || l.level_in <= AUDIBLE {
                l.quiet_run = 0;
            }
        }
        self.engaged = rate != 1.0;
    }
}

/// The RMS of interleaved samples (0 for none).
#[allow(clippy::cast_precision_loss, clippy::cast_possible_truncation)] // a level
fn rms(x: &[f32]) -> f32 {
    if x.is_empty() {
        return 0.0;
    }
    let sum: f64 = x.iter().map(|&s| f64::from(s) * f64::from(s)).sum();
    (sum / x.len() as f64).sqrt() as f32
}

#[cfg(test)]
mod tests {
    use super::*;

    const RATE: f64 = 48_000.0;

    /// A stereo tone of `hz` from frame `at` on, `frames` long, at `level`.
    #[allow(clippy::cast_precision_loss, clippy::cast_possible_truncation)]
    fn tone(hz: f64, at: u64, frames: usize, level: f32) -> Vec<f32> {
        let mut v = Vec::with_capacity(2 * frames);
        for i in 0..frames {
            let t = (at + i as u64) as f64 / RATE;
            let x = level * (2.0 * std::f64::consts::PI * hz * t).sin() as f32;
            v.push(x);
            v.push(0.5 * x);
        }
        v
    }

    /// A feeder: each bus a tone (`hz[b]`, 0 for silence), each mixed as the plan asks, continuing where it left off.
    struct Feed {
        hz: [f64; COUNT],
        at: [u64; COUNT],
        bufs: [Vec<f32>; COUNT],
    }

    impl Feed {
        fn new(hz: [f64; COUNT]) -> Self {
            Self { hz, at: [0; COUNT], bufs: Default::default() }
        }
        fn block(&mut self, plan: &[usize; COUNT]) -> &[Vec<f32>; COUNT] {
            for b in 0..COUNT {
                let n = plan[b];
                self.bufs[b] = if self.hz[b] > 0.0 { tone(self.hz[b], self.at[b], n, 0.2) } else { vec![0.0; 2 * n] };
                self.at[b] += n as u64;
            }
            &self.bufs
        }
    }

    fn with_settings<T>(music: bool, ambience: bool, f: impl FnOnce() -> T) -> T {
        static LOCK: std::sync::Mutex<()> = std::sync::Mutex::new(());
        let _g = LOCK.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
        set_realtime(MUSIC, music);
        set_realtime(AMBIENCE, ambience);
        let r = f();
        set_realtime(MUSIC, true);
        set_realtime(AMBIENCE, true);
        r
    }

    /// At 1× every bus mixes a whole block and the output is their sum, sample for sample: what the single mix gives
    /// (the carried patch's own test checks the buses against it).
    #[test]
    fn at_1x_the_output_is_the_sum_of_the_buses() {
        with_settings(true, true, || {
            let mut m = BusMix::new();
            let mut feed = Feed::new([220.0, 330.0, 150.0, 990.0, 0.0]);
            for _ in 0..20 {
                let plan = m.plan(1.0);
                assert_eq!(plan, [BLOCK; COUNT]);
                let bufs = feed.block(&plan).clone();
                m.push(&bufs);
                assert_eq!(m.out.len(), 2 * BLOCK);
                for i in 0..2 * BLOCK {
                    let sum: f32 = bufs.iter().map(|b| b[i]).sum();
                    assert!((m.out[i] - sum).abs() <= 1e-7, "frame {}: {} vs {sum}", i / 2, m.out[i]);
                }
            }
            assert!(!m.engaged());
            assert_eq!(m.sum_check().0, 20);
            assert!(m.sum_check().1 <= 1e-7);
        });
    }

    /// At ×2 and ×4 a real-time bus mixes, over a run, one frame for each frame put out, within a block (its
    /// reserve), and the output puts out 1,600 / rate frames a block with the fraction carried: the music keeps the
    /// wall clock, 48,000 frames a second within 0.5 %.
    #[test]
    fn a_real_time_bus_advances_with_the_wall_clock() {
        with_settings(true, true, || {
            for rate in [1.5, 2.0, 3.0, 4.0] {
                let mut m = BusMix::new();
                let mut feed = Feed::new([220.0, 330.0, 150.0, 0.0, 0.0]);
                let (mut out, mut music, mut blocks) = (0usize, 0usize, 0usize);
                for _ in 0..600 {
                    let plan = m.plan(rate);
                    music += plan[MUSIC];
                    assert_eq!(plan[VOICE], BLOCK);
                    let bufs = feed.block(&plan).clone();
                    m.push(&bufs);
                    out += m.out.len() / 2;
                    blocks += 1;
                }
                #[allow(clippy::cast_precision_loss)]
                let (out_f, music_f, ideal) = (out as f64, music as f64, blocks as f64 * 1600.0 / rate);
                // the output: the game's blocks at the rate (what the stretch holds back at the start aside)
                assert!((out_f - ideal).abs() < 2.0 * 1600.0, "×{rate}: {out} out for {ideal:.0}");
                // the music: one frame mixed for each one put out, its reserve ahead
                assert!(music_f >= out_f && music_f - out_f <= (RESERVE + 2 * MAX_PERIOD) as f64, "×{rate}: music {music}, out {out}");
                assert!((music_f / out_f - 1.0).abs() < 0.005, "×{rate}: music {:.4} of the wall clock", music_f / out_f);
            }
        });
    }

    /// A rate whose block isn't a whole number of frames carries the fraction: over 3 blocks at ×1.5, 3,200 frames, and
    /// the nominal count never strays a frame from the ideal.
    #[test]
    fn the_nominal_count_carries_its_fraction() {
        let mut m = BusMix::new();
        let mut total = 0usize;
        let mut ideal = 0.0f64;
        for rate in [1.5, 1.5, 1.5, 3.0, 3.0, 3.0, 1.75, 1.75, 1.75, 1.75] {
            let (n, carry) = m.nominal_at(BusMix::effective(rate));
            m.carry = carry;
            total += n;
            ideal += 1600.0 / rate;
            #[allow(clippy::cast_precision_loss)]
            let off = (total as f64 - ideal).abs();
            assert!(off < 1.0, "×{rate}: {total} for {ideal}");
        }
    }

    /// Music at the game's speed when the setting says so: it mixes whole blocks and goes through a stretch like the
    /// voices.
    #[test]
    fn the_setting_puts_the_music_at_the_games_speed() {
        with_settings(false, true, || {
            let mut m = BusMix::new();
            let mut feed = Feed::new([220.0, 330.0, 0.0, 0.0, 0.0]);
            for _ in 0..30 {
                let plan = m.plan(2.0);
                assert_eq!(plan[MUSIC], BLOCK, "music follows the game");
                assert!(plan[AMBIENCE] < BLOCK, "ambience in real time");
                let bufs = feed.block(&plan).clone();
                m.push(&bufs);
            }
            let st = m.stats();
            assert!(!st[MUSIC].realtime && st[MUSIC].held > 0, "the music is stretched");
            assert!(st[AMBIENCE].realtime);
        });
    }

    /// No bus goes silent while it has sound, at any rate, through rate changes and one-shots starting on a bus that
    /// plays already.
    #[test]
    fn no_bus_goes_silent_while_it_has_sound() {
        with_settings(true, true, || {
            let mut m = BusMix::new();
            let mut feed = Feed::new([220.0, 0.0, 150.0, 0.0, 0.0]);
            let rates = [1.0, 1.0, 1.5, 1.5, 1.5, 2.0, 2.0, 2.0, 4.0, 4.0, 1.0, 1.0, 2.0, 2.0, 1.0, 1.0, 1.0, 1.0];
            for (k, &rate) in rates.iter().cycle().take(rates.len() * 10).enumerate() {
                // a one-shot on the effects bus now and then, ambience joining later
                feed.hz[EFFECTS] = if k % 7 < 3 { 990.0 } else { 0.0 };
                if k == 40 {
                    feed.hz[AMBIENCE] = 330.0;
                }
                let plan = m.plan(rate);
                let bufs = feed.block(&plan).clone();
                m.push(&bufs);
            }
            for (b, s) in m.stats().iter().enumerate() {
                assert_eq!(s.worst_quiet, 0, "{} went silent with sound in", NAMES[b]);
                assert_eq!(s.dropped, 0, "{} dropped frames", NAMES[b]);
            }
        });
    }

    /// Steady tones through every change of rate (1× to ×1.5, ×2, ×4 and back) come out without a click: the largest
    /// second difference across the whole run stays near the tones' own (a click is a step of the signal's size).
    #[test]
    fn the_joins_at_rate_changes_have_no_click() {
        with_settings(true, true, || {
            let mut m = BusMix::new();
            let mut feed = Feed::new([220.0, 330.0, 150.0, 110.0, 0.0]);
            // the last two frames out (the first second difference needs two before it: none at the run's start)
            let mut prev: Vec<f32> = Vec::with_capacity(2);
            let mut worst = 0.0f32;
            let rates = [1.0, 1.0, 1.5, 1.5, 2.0, 2.0, 4.0, 4.0, 1.0, 1.0, 2.0, 1.0, 1.5, 1.0];
            for &rate in rates.iter().cycle().take(rates.len() * 8) {
                let plan = m.plan(rate);
                let bufs = feed.block(&plan).clone();
                m.push(&bufs);
                for f in m.out.as_chunks::<2>().0 {
                    if let [a, b] = prev[..] {
                        worst = worst.max((f[0] - 2.0 * b + a).abs());
                        prev[0] = b;
                        prev[1] = f[0];
                    } else {
                        prev.push(f[0]);
                    }
                }
            }
            // the tones' own: Σ 0.2 · (2π f / 48 k)² ≈ 0.0006 (measured 0.0006 here; slice 2's one stretch of the same
            // sum reads 0.003 at ×4); one sample of a 0.8 sum jumping is ~0.8
            assert!(worst < 0.005, "a step of {worst} at a join");
        });
    }

    /// The stretched buses stay lined up with one another: an effect that starts while a voice plays already comes out
    /// with a burst the voice has at the same game time, within a period. Voice on the left only, the effect on the
    /// right only, so each onset reads apart.
    #[test]
    #[allow(clippy::cast_precision_loss, clippy::cast_possible_truncation)]
    fn the_stretched_buses_stay_lined_up() {
        with_settings(true, true, || {
            for rate in [1.5, 2.0, 3.0] {
                let mut m = BusMix::new();
                let mut out = Vec::new();
                let mut at = 0u64;
                for k in 0..60 {
                    let plan = m.plan(rate);
                    let mut bufs: [Vec<f32>; COUNT] = std::array::from_fn(|b| vec![0.0; 2 * plan[b]]);
                    for i in 0..BLOCK {
                        let t = (at + i as u64) as f64 / RATE;
                        // the voice: a quiet hum all along, a loud 2 kHz burst of 20 ms at block 20
                        let burst = if k == 20 && i < 960 { 0.5 * (2.0 * std::f64::consts::PI * 2000.0 * t).sin() } else { 0.0 };
                        bufs[VOICE][2 * i] = (0.02 * (2.0 * std::f64::consts::PI * 150.0 * t).sin() + burst) as f32;
                        bufs[EFFECTS][2 * i + 1] = burst as f32;
                    }
                    at += BLOCK as u64;
                    m.push(&bufs);
                    out.extend_from_slice(&m.out);
                }
                let onset = |c: usize| out.as_chunks::<2>().0.iter().position(|f| f[c].abs() > 0.25);
                let (v, e) = (onset(0).expect("the voice's burst"), onset(1).expect("the effect's burst"));
                assert!(v.abs_diff(e) <= MAX_PERIOD, "×{rate}: voice at {v}, effect at {e}");
            }
        });
    }

    /// Nothing grows after the first blocks (no allocation per block).
    #[test]
    fn nothing_grows_after_the_first_blocks() {
        with_settings(true, true, || {
            let mut m = BusMix::new();
            let mut feed = Feed::new([220.0, 330.0, 150.0, 990.0, 440.0]);
            let caps = |m: &BusMix| (m.out.capacity(), m.lanes.iter().map(|l| l.queue.capacity()).collect::<Vec<_>>());
            let before = caps(&m);
            for &rate in [1.0, 2.0, 4.0, 1.5, 0.5, 0.25, 8.0, 12.0, 16.0, 1.0].iter().cycle().take(200) {
                let plan = m.plan(rate);
                let bufs = feed.block(&plan).clone();
                m.push(&bufs);
            }
            assert_eq!(caps(&m), before);
        });
    }

    /// Lane B318 review: voice and effects buses stretched at ×12 and ×16 alongside real-time music and ambience
    /// produce finite samples with no dropped frames, no silent stalls, and no buffer growth.
    #[test]
    fn voice_and_effects_stretch_at_12x_and_16x_alongside_realtime_music() {
        with_settings(true, true, || {
            for rate in [12.0, 16.0] {
                let mut m = BusMix::new();
                let mut feed = Feed::new([220.0, 330.0, 150.0, 990.0, 0.0]);
                let caps = |m: &BusMix| (m.out.capacity(), m.lanes.iter().map(|l| l.queue.capacity()).collect::<Vec<_>>());
                let before = caps(&m);
                let (mut out_frames, mut music_frames) = (0usize, 0usize);
                for k in 0..120 {
                    let r = if k < 100 { rate } else { 1.0 };
                    let plan = m.plan(r);
                    if k < 100 {
                        music_frames += plan[MUSIC];
                        assert_eq!(plan[VOICE], BLOCK);
                        assert_eq!(plan[EFFECTS], BLOCK);
                    }
                    let bufs = feed.block(&plan).clone();
                    m.push(&bufs);
                    assert!(m.out.iter().all(|x| x.is_finite()), "×{rate} block {k}: non-finite sample");
                    if k < 100 {
                        out_frames += m.out.len() / 2;
                    }
                }
                assert_eq!(caps(&m), before, "×{rate}: buffers grew");
                for (b, s) in m.stats().iter().enumerate() {
                    assert_eq!(s.dropped, 0, "×{rate} {} dropped frames", NAMES[b]);
                    assert_eq!(s.worst_quiet, 0, "×{rate} {} went silent", NAMES[b]);
                }
                assert!(music_frames >= out_frames && music_frames - out_frames <= RESERVE + 2 * MAX_PERIOD,
                    "×{rate}: music {music_frames}, out {out_frames}");
            }
        });
    }

    /// Lane B356 review: after a partial pause leaves real-time music/ambience ring buffers out of step with stretched
    /// buses at >1× speed, realigning against the actual emitted WSOLA count converges to exact lockstep in 1 block.
    #[test]
    fn realtime_bus_realigns_in_one_block_at_2x_despite_wsola_variance() {
        with_settings(true, true, || {
            let mut m = BusMix::new();
            let mut feed = Feed::new([220.0, 330.0, 150.0, 990.0, 440.0]);
            for _ in 0..20 {
                let plan = m.plan(2.0);
                let bufs = feed.block(&plan).clone();
                m.push(&bufs);
            }
            let mut ring_queued = [3800usize, 3800, 4560, 4560, 4560];
            for step in 0..10 {
                let plan = m.plan_paused(2.0, 0, &ring_queued);
                let bufs = feed.block(&plan).clone();
                m.push(&bufs);
                for (q, out) in ring_queued.iter_mut().zip(&m.bus_out) {
                    *q += out.len() / 2;
                }
                assert_eq!(
                    ring_queued[MUSIC], ring_queued[MOVIE],
                    "step {step}: music ring ({}) should lock to movie ring ({})",
                    ring_queued[MUSIC], ring_queued[MOVIE]
                );
                assert_eq!(
                    ring_queued[AMBIENCE], ring_queued[MOVIE],
                    "step {step}: ambience ring ({}) should lock to movie ring ({})",
                    ring_queued[AMBIENCE], ring_queued[MOVIE]
                );
            }
        });
    }
}


/// Lane B470 (audio-volumes): the census of every sound the game has (each FEV project's events: folder, group, loop)
/// and the player's level that reaches it. Every music event must reach the Music level, every other bus one of the
/// player's levels (the movie's stream only Master).
#[cfg(test)]
mod level_census {
    use super::*;
    use std::collections::BTreeMap;

    /// FFXU's bus of an event: `ffx_sound::replay`'s `project_bus` + `event_bus` (private there), by the project's
    /// top folder under `sound_pc/`, the event's group and whether its first layer is a one-shot.
    fn bus_of(top: &str, group: &str, oneshot: bool) -> usize {
        match top {
            "music" | "music_ps2" => MUSIC,
            "voice" => VOICE,
            _ if group == "loop" && !oneshot => AMBIENCE,
            _ => EFFECTS,
        }
    }

    /// The slider kind (`media::LEVEL_COMMANDS`: 1 Music, 2 Voice, 3 Sound effects) a sound of `top`/`group`
    /// should follow, by what it is: music is anything in a music folder or a group named for music.
    fn slider_for(top: &str, group: &str) -> usize {
        if top.starts_with("music") || group.eq_ignore_ascii_case("music") || group.to_ascii_lowercase().contains("bgm") {
            1
        } else if top == "voice" || group.eq_ignore_ascii_case("voice") {
            2
        } else {
            3
        }
    }

    #[test]
    fn every_bus_has_a_level_and_only_the_movie_follows_master_alone() {
        for (bus, level) in LEVEL_OF_BUS.iter().enumerate() {
            assert_eq!(level.is_none(), bus == MOVIE, "bus {} level {level:?}", NAMES[bus]);
        }
        assert_eq!(LEVEL_OF_BUS[bus_of("music", "music", false)], Some(1));
        assert_eq!(LEVEL_OF_BUS[bus_of("music_ps2", "music", true)], Some(1));
        assert_eq!(LEVEL_OF_BUS[bus_of("voice", "voice", true)], Some(2));
        assert_eq!(LEVEL_OF_BUS[bus_of("sfx", "loop", false)], Some(3));
        assert_eq!(LEVEL_OF_BUS[bus_of("sfx", "nonloop", true)], Some(3));
    }

    /// Every event of the game's 1260 FEV projects: the level FFXU's mix gives it is the slider it names, and a
    /// level set on that slider silences its bus in FFXU's own mix.
    #[test]
    fn every_game_sound_reaches_the_slider_it_names() {
        let Some(dir) = crate::test_support::game_dir("buses::level_census::every_game_sound_reaches_the_slider_it_names")
        else {
            return;
        };
        let archive = ffx_vbf::Archive::open(dir.join("data/FFX_Data.vbf")).expect("FFX_Data.vbf");
        // (top, group, bus) -> events
        let mut census: BTreeMap<(String, String, usize), usize> = BTreeMap::new();
        let mut projects = 0;
        fn walk(g: &ffx_sound::fev::Group, top: &str, census: &mut BTreeMap<(String, String, usize), usize>) {
            for ev in &g.events {
                let oneshot = ev.layers.first().is_some_and(|l| l.oneshot);
                *census.entry((top.to_owned(), g.name.clone(), bus_of(top, &g.name, oneshot))).or_default() += 1;
            }
            for s in &g.groups {
                walk(s, top, census);
            }
        }
        for e in archive.entries() {
            let lower = e.path.to_ascii_lowercase();
            let Some(at) = lower.find("sound_pc/") else { continue };
            if !lower.ends_with(".fev") {
                continue;
            }
            let top = lower[at + 9..].split('/').next().unwrap_or("").to_owned();
            let bytes = archive.read(e).expect("read FEV");
            let p = ffx_sound::fev::Project::parse(&bytes).unwrap_or_else(|err| panic!("{}: {err:?}", e.path));
            projects += 1;
            for g in &p.groups {
                walk(g, &top, &mut census);
            }
        }
        assert!(projects > 1000, "only {projects} FEV projects");
        let mut wrong = Vec::new();
        let mut music = 0;
        for ((top, group, bus), n) in &census {
            let want = slider_for(top, group);
            if want == 1 {
                music += n;
            }
            if LEVEL_OF_BUS[*bus] != Some(want) {
                wrong.push(format!("{top}/{group} ({n} events) on {} → level {:?}, wants {want}", NAMES[*bus], LEVEL_OF_BUS[*bus]));
            }
        }
        eprintln!("level census: {projects} projects, {} rows, {music} music events", census.len());
        for ((top, group, bus), n) in &census {
            eprintln!("  {top:10} {group:12} {:9} {n}", NAMES[*bus]);
        }
        assert!(music > 0, "no music events found");
        assert!(wrong.is_empty(), "sounds that miss their slider:\n{}", wrong.join("\n"));

        // and the level reaches the bus in FFXU's own mix: each slider at 0 silences every bus it names
        let q = crate::platform::AudioQueue::default();
        for kind in 1..=3 {
            for k in 1..=3 {
                q.set_level(k, 100);
            }
            assert!(q.set_level(kind, 0), "slider {kind} reaches no bus");
            let levels = q.bus_levels();
            for (top, group, bus) in census.keys() {
                let silenced = levels[*bus] == 0.0;
                assert_eq!(silenced, slider_for(top, group) == kind, "slider {kind}: {top}/{group} on {}", NAMES[*bus]);
            }
        }
    }
}
