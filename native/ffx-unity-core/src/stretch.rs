// SPDX-License-Identifier: MIT OR Apache-2.0

//! Time-stretch for the game's mix at speeds other than 1×: the sound plays at the game's speed with its pitch
//! unchanged (B18, `docs/lanes/briefs/B18-movie-speed.md`).
//!
//! [`TimeStretch`] is the seam: [`Wsola`] is the one in use; [`Stretcher`] passes the sound through at 1×. Another
//! algorithm (a spectral one, e.g. Signalsmith Stretch) can implement the trait and replace [`Wsola::new`] in
//! [`Stretcher::new`], one line, without touching the mix.
//!
//! [`Wsola`] is a pitch-synchronous overlap-add, written for this crate after the method of Sonic (Bill Cox's
//! library, Apache-2.0; no code taken). It finds the period of the signal by the average magnitude difference, first
//! on a decimated mono copy, then on the full signal, to a fraction of a frame (the minimum of the difference is a V;
//! the V's vertex is the period). Speeding up cross-fades a period into the one a true period later and goes on from
//! there; slowing down plays a period, then cross-fades into it again from a true period back. Between those it copies
//! input as it is, as far as the rate allows. Above 2× (below 0.5×) the cross-fade is shortened, as in Sonic.
//!
//! The input position is kept to a fraction of a frame and every read interpolates (Lanczos, 6 taps: flat to within
//! 0.4 dB up to 16 kHz, where a linear one loses 3.4 dB), so a splice lands exactly one true period on: a steady tone keeps its pitch to within hundredths of a cent at any rate (an integer position
//! would lose the period's fraction at each splice and drift flat in proportion to the rate). Transients in dense
//! music are smeared a little more than by a spectral method. The delay is the search window, [`MAX_PERIOD`] × 2
//! frames (26.7 ms at 48 kHz).
//!
//! Nothing allocates per block: buffers are reserved at [`Wsola::new`] for the largest block, and the input only
//! shrinks by draining.

/// The shortest and longest period searched, in frames (75 Hz to 600 Hz at 48 kHz: voices and most notes; higher
/// pitches use a multiple of their period). The search window, twice the longest, is the stretch's delay: 26.7 ms.
pub const MIN_PERIOD: usize = 80;
pub const MAX_PERIOD: usize = 640;
/// The decimation of the period search (4: a 12 kHz mono copy).
const SKIP: usize = 4;
/// The interpolation's taps (Lanczos, a = 3), and the frames kept before the output position for them.
const TAPS: usize = 6;
const HISTORY: usize = TAPS / 2 - 1;
/// The frames kept after the furthest read for them.
const AHEAD: usize = TAPS / 2;
/// The cross-fade from the stretch's position (a fraction of a frame) to the input as it is, at the switch to 1×
/// (10 ms).
const FLUSH_FADE: usize = 480;
/// Rates within this of 1 play unstretched.
pub const BYPASS_WITHIN: f64 = 0.01;
/// The rates a stretch takes: the game speeds the host's clock takes (`ffx_host::clock::SPEEDS`; up to 16 since lane
/// B318, carried patch `docs/upstream/ffx-host-clock-speed-16.patch`), which the mix follows.
pub const RATES: std::ops::RangeInclusive<f64> = 0.25..=16.0;

/// A time-stretch of interleaved stereo at the mix's rate (48 kHz).
pub trait TimeStretch: Send {
    /// Takes `input` (interleaved stereo) and appends what can be played now to `out`, at `rate` (2: twice as fast,
    /// the same pitch). `out` must have room reserved; the stretch never grows it beyond `input.len() / rate` plus
    /// its delay.
    fn process(&mut self, input: &[f32], rate: f64, out: &mut Vec<f32>);
    /// The frames between a frame going in and coming out, at most.
    fn latency_frames(&self) -> usize;
    /// The input frames held now (not yet out): at `rate`, they delay what follows by `held / rate` frames.
    fn held_frames(&self) -> usize;
    /// Forgets what is held (a flush, a skip, a pause of the output).
    fn reset(&mut self);
    /// Appends what is held and then `next` (the first block at 1×, at most the largest block), unstretched, to `out`
    /// and forgets it: the way back to 1× without a gap or a click. What follows `next` is the input as it is.
    fn flush(&mut self, next: &[f32], out: &mut Vec<f32>);
}

/// The pitch-synchronous overlap-add (see the module documentation).
#[derive(Debug)]
pub struct Wsola {
    /// Interleaved stereo waiting to be processed, after [`HISTORY`] frames already played (the output position is
    /// frame [`HISTORY`]).
    input: Vec<f32>,
    /// Where the next output frame starts in `input`, past its first whole frame: 0 <= `phase` < 1.
    phase: f64,
    /// The mono decimated copy the coarse period search reads (reused).
    down: Vec<f32>,
    /// Frames still to copy as they are, after the last splice.
    copy_left: usize,
    /// The whole period found last (a hint for the next search; 0 before).
    last_period: usize,
    /// The fraction of a frame the copy lengths couldn't hold, carried to the next.
    debt: f64,
}

/// One read's first tap (a frame of [`Wsola::input`], before the read's first frame) and weights.
#[derive(Debug)]
struct Reader {
    first: isize,
    taps: [f32; TAPS],
}

impl Wsola {
    /// A stretch with room for blocks of up to `max_block` frames.
    #[must_use]
    pub fn new(max_block: usize) -> Self {
        let held = HISTORY + max_block + 2 * MAX_PERIOD + 2 + AHEAD;
        let mut s = Self {
            input: Vec::with_capacity(2 * held),
            phase: 0.0,
            down: Vec::with_capacity(2 * MAX_PERIOD / SKIP + 1),
            copy_left: 0,
            last_period: 0,
            debt: 0.0,
        };
        s.reset();
        s
    }

    /// The frames from the output position on.
    fn frames(&self) -> usize {
        (self.input.len() / 2).saturating_sub(HISTORY)
    }

    /// `len` frames rounded down, the fraction carried to the next call.
    #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // >= 0, small
    fn whole(&mut self, len: f64) -> usize {
        let len = len.max(0.0) + self.debt;
        let whole = len.floor();
        self.debt = len - whole;
        whole as usize
    }

    /// A read of frames from `start` frames past the output position on: the first tap's frame and the weights
    /// (the fraction is the same for every frame of a read, so the weights are worked out once).
    #[allow(clippy::cast_possible_truncation)] // in range
    fn reader(&self, start: f64) -> Reader {
        let pos = self.phase + start;
        let whole = pos.floor();
        let mut taps = [0.0_f32; TAPS];
        let frac = pos - whole;
        if frac < 1e-9 {
            taps[HISTORY] = 1.0;
        } else {
            let mut sum = 0.0;
            for (k, w) in taps.iter_mut().enumerate() {
                #[allow(clippy::cast_precision_loss)] // small
                let x = k as f64 - HISTORY as f64 - frac;
                let px = std::f64::consts::PI * x;
                let v = 3.0 * px.sin() * (px / 3.0).sin() / (px * px);
                *w = v as f32;
                sum += v;
            }
            for w in &mut taps {
                *w = (f64::from(*w) / sum) as f32;
            }
        }
        // the frame of the first tap, in `input` (HISTORY frames before the output position are kept)
        Reader { first: whole as isize, taps }
    }

    /// Frame `i` of a read (frames past what is held repeat its ends).
    #[allow(clippy::cast_possible_wrap, clippy::cast_sign_loss)] // small, in range
    fn at(&self, r: &Reader, i: usize) -> (f32, f32) {
        let x = &self.input;
        let last = (x.len() / 2) as isize - 1;
        let first = r.first + i as isize;
        let (mut l, mut rr) = (0.0, 0.0);
        if first >= 0 && first + TAPS as isize - 1 <= last {
            let k = 2 * first as usize;
            for (t, w) in r.taps.iter().enumerate() {
                l += x[k + 2 * t] * w;
                rr += x[k + 2 * t + 1] * w;
            }
        } else {
            for (t, w) in r.taps.iter().enumerate() {
                let k = 2 * (first + t as isize).clamp(0, last) as usize;
                l += x[k] * w;
                rr += x[k + 1] * w;
            }
        }
        (l, rr)
    }

    /// Appends `n` frames from `start` frames past the output position.
    fn copy(&self, start: f64, n: usize, out: &mut Vec<f32>) {
        let r = self.reader(start);
        for i in 0..n {
            let (l, rr) = self.at(&r, i);
            out.push(l);
            out.push(rr);
        }
    }

    /// Appends `n` frames cross-fading from the frames at `from` (fading out) into those at `into` (fading in).
    #[allow(clippy::cast_precision_loss)] // small counts
    fn fade(&self, from: f64, into: f64, n: usize, out: &mut Vec<f32>) {
        let len = n as f32;
        let (a, b) = (self.reader(from), self.reader(into));
        for i in 0..n {
            let t = (i as f32 + 0.5) / len;
            let (al, ar) = self.at(&a, i);
            let (bl, br) = self.at(&b, i);
            // equal-power would lift uncorrelated material; the periods match, so a linear fade keeps the level
            out.push(al * (1.0 - t) + bl * t);
            out.push(ar * (1.0 - t) + br * t);
        }
    }

    /// Moves the output position on by `frames` (a fraction of a frame allowed), dropping the input passed (but for
    /// the [`HISTORY`] frames the interpolation reads before it).
    #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // >= 0, in range
    fn consume(&mut self, frames: f64) {
        let pos = self.phase + frames.max(0.0);
        let whole = (pos.floor() as usize).min(self.frames());
        self.phase = pos - whole as f64;
        self.input.drain(..2 * whole);
    }

    /// The period at the output position: the whole period (the lengths of the splices) and the true one, to a
    /// fraction of a frame (where the splices read). By the least average magnitude difference between a window and
    /// the same window one period on, first on the decimated mono copy, then on the full signal around that, then
    /// the vertex of the V the difference makes around its minimum.
    #[allow(clippy::cast_precision_loss)] // periods are small
    fn period(&mut self) -> (usize, f64) {
        let mono = |x: &[f32], f: usize| x[2 * (HISTORY + f)] + x[2 * (HISTORY + f) + 1];
        let coarse_frames = 2 * MAX_PERIOD / SKIP;
        self.down.clear();
        for i in 0..coarse_frames {
            let mut s = 0.0;
            for k in 0..SKIP {
                s += mono(&self.input, i * SKIP + k);
            }
            self.down.push(s);
        }
        let (lo, hi) = (MIN_PERIOD / SKIP, MAX_PERIOD / SKIP);
        let mut best = (f32::MAX, lo);
        for p in lo..=hi {
            // the same window length for every period, so the differences compare
            let mut d = 0.0;
            for i in 0..hi {
                d += (self.down[i] - self.down[i + p]).abs();
            }
            // a little preference for the last period: steadier on noisy frames
            if self.last_period != 0 && p * SKIP == self.last_period {
                d *= 0.97;
            }
            if d < best.0 {
                best = (d, p);
            }
        }
        let full = |p: usize| -> f32 {
            let mut d = 0.0;
            for i in 0..MAX_PERIOD {
                d += (mono(&self.input, i) - mono(&self.input, i + p)).abs();
            }
            d
        };
        let centre = best.1 * SKIP;
        let (lo, hi) = (centre.saturating_sub(SKIP).max(MIN_PERIOD), (centre + SKIP).min(MAX_PERIOD));
        let mut fine = (f32::MAX, centre);
        for p in lo..=hi {
            let d = full(p);
            if d < fine.0 {
                fine = (d, p);
            }
        }
        let p = fine.1;
        let (before, after) = (full(p - 1), full(p + 1));
        let rise = before.max(after) - fine.0;
        let frac = if rise > 0.0 { (0.5 * (before - after) / rise).clamp(-0.5, 0.5) } else { 0.0 };
        self.last_period = p;
        (p, p as f64 + f64::from(frac))
    }
}

impl TimeStretch for Wsola {
    #[allow(clippy::cast_precision_loss)] // lengths
    fn process(&mut self, input: &[f32], rate: f64, out: &mut Vec<f32>) {
        let rate = rate.clamp(*RATES.start(), *RATES.end());
        self.input.extend_from_slice(input);
        if (rate - 1.0).abs() < f64::EPSILON {
            // nothing to splice: the sound as it is (a splice's copy length would be infinite)
            let n = self.frames().saturating_sub(AHEAD + 1);
            self.copy(0.0, n, out);
            self.consume(n as f64);
            self.copy_left = 0;
            return;
        }
        loop {
            if self.copy_left > 0 {
                // input as it is, between two splices (keeps frames back for the interpolation)
                let n = self.copy_left.min(self.frames().saturating_sub(AHEAD + 1));
                if n == 0 {
                    return;
                }
                self.copy(0.0, n, out);
                self.consume(n as f64);
                self.copy_left -= n;
                continue;
            }
            // a period search reads two of the longest periods and one frame more; the splice, the interpolation's
            // taps beyond
            if self.frames() < 2 * MAX_PERIOD + 2 + AHEAD {
                return;
            }
            let (p, true_period) = self.period();
            let pf = p as f64;
            if rate > 1.0 {
                if rate < 2.0 {
                    // a period faded into the one a true period on: a true period of time removed
                    self.fade(0.0, true_period, p, out);
                    self.consume(true_period + pf);
                    self.copy_left = self.whole(pf * (2.0 - rate) / (rate - 1.0));
                } else {
                    // a period removed over a shorter fade: n out for a true period and n in
                    let n = self.whole(pf / (rate - 1.0)).clamp(1, p);
                    self.fade(0.0, true_period, n, out);
                    self.consume(true_period + n as f64);
                }
            } else if rate >= 0.5 {
                // a period, then the next faded into a repeat of it (a true period back): a true period added
                self.copy(0.0, p, out);
                self.fade(pf, pf - true_period, p, out);
                self.consume(2.0 * pf - true_period);
                self.copy_left = self.whole(pf * (2.0 * rate - 1.0) / (1.0 - rate));
            } else {
                // a period repeated over a shorter fade: p + n out for n in
                let n = self.whole(pf * rate / (1.0 - rate)).clamp(1, p);
                self.copy(0.0, p, out);
                self.fade(pf, pf - true_period, n, out);
                self.consume(pf - true_period + n as f64);
            }
        }
    }

    fn latency_frames(&self) -> usize {
        2 * MAX_PERIOD
    }

    fn held_frames(&self) -> usize {
        self.frames()
    }

    fn reset(&mut self) {
        self.input.clear();
        // silence before the start, for the interpolation
        self.input.resize(2 * HISTORY, 0.0);
        self.phase = 0.0;
        self.copy_left = 0;
        self.last_period = 0;
        self.debt = 0.0;
    }

    #[allow(clippy::cast_precision_loss)] // small counts
    fn flush(&mut self, next: &[f32], out: &mut Vec<f32>) {
        // what is held, then `next`, from the output position on. The position is a fraction of a frame past a whole
        // one, and what follows is the input as it is (whole frames): cross-fade from the one read to the other.
        self.input.extend_from_slice(next);
        let n = self.frames();
        let fade = n.min(FLUSH_FADE);
        let (a, b) = (self.reader(0.0), self.reader(-self.phase));
        for i in 0..n {
            let (bl, br) = self.at(&b, i);
            if i < fade {
                let t = (i as f32 + 0.5) / fade as f32;
                let (al, ar) = self.at(&a, i);
                out.push(al * (1.0 - t) + bl * t);
                out.push(ar * (1.0 - t) + br * t);
            } else {
                out.push(bl);
                out.push(br);
            }
        }
        self.reset();
    }
}

/// The speed the player asked for (`f64` bits), published by the game when it changes (`Game::set_speed` and the
/// boot); 1 until then.
static REQUESTED: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(0x3ff0_0000_0000_0000);

/// The stretch is allowed (the default): off, the mix plays as it is at every speed (a test's baseline, and a way
/// out should the stretch misbehave).
static ENABLED: std::sync::atomic::AtomicBool = std::sync::atomic::AtomicBool::new(true);

/// Allows the stretch or turns it off (the mix as it is at every speed).
pub fn set_enabled(on: bool) {
    ENABLED.store(on, std::sync::atomic::Ordering::Release);
}

/// Whether the stretch is allowed.
#[must_use]
pub fn enabled() -> bool {
    ENABLED.load(std::sync::atomic::Ordering::Acquire)
}

/// Publishes the requested speed for the mix.
pub fn set_requested(speed: f64) {
    REQUESTED.store(speed.to_bits(), std::sync::atomic::Ordering::Release);
}

/// The requested speed.
#[must_use]
pub fn requested() -> f64 {
    f64::from_bits(REQUESTED.load(std::sync::atomic::Ordering::Acquire))
}

/// The game's speed as the sound should follow it: the speed its updates actually run at (30 a second at 1×; the
/// host reaches about ×3.15 in the field and ×1.6 in a movie on test-box, whatever is asked above that), measured all
/// the time over windows of at least [`GameRate::WINDOW`] seconds without a stall in them, and smoothed. A new
/// request plays at 1× until a window has read the speed it gives (starting at the request put the sound 0.6 s ahead
/// at ×8). When the updates stop (the host's pause, the Esc menu, a load) for
/// [`GameRate::STALL`] seconds, 1: what plays then (menu music) plays at its own tempo. At a requested 1× it is
/// exactly 1, so the mix is bypassed.
///
/// The measured speed alone would let the sound drift: it is smoothed and clamped (a reading above the request is
/// clipped, one below is not, so its mean is low: 2–3 % on test-box), and nothing would bring a stretch that ran slow
/// back. So while the stretch runs, the rate also closes the gap between the game's clock (its updates since the
/// stretch started, at 30 a second) and the sound's (the mixed seconds since then): a gap of `e` seconds adds
/// `e /` [`GameRate::CATCH_UP`] to the rate, allowed up to [`GameRate::OVER`] past the request (or the speed reached),
/// and a small lasting gap (under [`GameRate::TRIM_WITHIN`]) builds a trim, the loop's integral part. Over a run the sound then
/// keeps the game's time (a stall, a change of speed and the switch to 1× start the clocks again).
#[derive(Debug, Clone)]
pub struct GameRate {
    at: f64,
    /// The update count at the window's start.
    updates: u32,
    /// The update count at the last call.
    seen: u32,
    /// The time of the last call that saw an update.
    last_change: f64,
    measured: f64,
    rate: f64,
    started: bool,
    /// The clocks' start while the stretch runs: the update count, the mixed seconds and the request (`None`: 1×).
    anchor: Option<(u32, f64, f64)>,
    /// The game's clock less the sound's at the last observation, in seconds (0 at 1×).
    gap: f64,
    /// The integral of the gap (over [`GameRate::INTEGRAL`]): the rate a lasting bias in the measured speed needs.
    trim: f64,
    /// The time of the last observation.
    at_last: f64,
    /// The longest time without an update in the current window (a window with a stall in it is not a measurement).
    quiet: f64,
    /// The next window's reading is taken as it is (the request changed: the old speed says nothing of the new).
    fresh: bool,
    /// The request at the last observation.
    last_request: f64,
}

impl Default for GameRate {
    fn default() -> Self {
        Self {
            at: 0.0,
            updates: 0,
            seen: 0,
            last_change: 0.0,
            measured: 1.0,
            rate: 1.0,
            started: false,
            anchor: None,
            gap: 0.0,
            trim: 0.0,
            at_last: 0.0,
            quiet: 0.0,
            fresh: true,
            last_request: 1.0,
        }
    }
}

impl GameRate {
    /// Seconds a measurement spans at least.
    pub const WINDOW: f64 = 0.25;
    /// Seconds without an update before the sound goes back to 1×.
    pub const STALL: f64 = 0.25;
    /// Game updates a second at 1×.
    pub const UPDATES: f64 = 30.0;
    /// Seconds over which a gap between the game's clock and the sound's is closed.
    pub const CATCH_UP: f64 = 2.0;
    /// How far past the requested speed the catch-up may take the rate (a fraction of it).
    pub const OVER: f64 = 0.1;
    /// Seconds over which a lasting gap builds the trim (the loop's integral part: with the proportional part alone, a
    /// measured speed a little off leaves the gap standing where the two balance).
    pub const INTEGRAL: f64 = 8.0;
    /// The largest gap (game seconds) the trim integrates: two updates.
    pub const TRIM_WITHIN: f64 = 6.0 / Self::UPDATES;
    /// The longest time without an update a window may hold and still measure the game's speed.
    pub const QUIET: f64 = 0.1;

    /// The game's clock less the sound's, in seconds, at the last observation (0 at 1×).
    #[must_use]
    pub fn gap(&self) -> f64 {
        self.gap
    }

    /// Seconds since the last observation that saw an update, at `now` (the time a stall has run, while it is detected).
    #[must_use]
    pub fn since_update(&self, now: f64) -> f64 {
        now - self.last_change
    }

    /// Keeps the sound at 1× for now (the stretch may not start yet): the clocks start again at the next observation.
    pub fn hold(&mut self) -> f64 {
        self.anchor = None;
        self.gap = 0.0;
        self.trim = 0.0;
        self.rate = 1.0;
        self.rate
    }

    /// Re-bases the window and stall clock after an audio pause held game updates still, preserving the pre-pause
    /// measured speed so the first block after resume does not dip to 1× on a false stall (lane B356).
    pub fn resume(&mut self, updates: u32, now: f64) {
        if !self.started {
            return;
        }
        self.at = now;
        self.at_last = now;
        self.updates = updates;
        self.seen = updates;
        self.last_change = now;
        self.quiet = 0.0;
        self.anchor = None;
        self.gap = 0.0;
        self.trim = 0.0;
    }

    /// The rate now, from the requested speed, the game's update count `updates` (wrapping), the seconds of mix
    /// stretched so far `mixed`, and the time `now` in seconds.
    #[must_use]
    pub fn observe(&mut self, requested: f64, updates: u32, mixed: f64, now: f64) -> f64 {
        let requested = if requested.is_nan() { 1.0 } else { requested.clamp(*RATES.start(), *RATES.end()) };
        if !self.started {
            // nothing measured yet: 1× until the first window reads the game's speed
            *self = Self { at: now, at_last: now, updates, seen: updates, last_change: now, measured: 1.0, started: true, last_request: requested, ..Self::default() };
        }
        // an update since the last call (not since the window's start: that would keep the stall from counting until
        // the window closed, and hold the clock between updates at the last one)
        let moved = updates.wrapping_sub(self.seen);
        if moved > 0 && moved < 1 << 30 {
            self.last_change = now;
        }
        self.seen = updates;
        self.quiet = self.quiet.max(now - self.last_change);
        if requested != self.last_request {
            // a new request: the game's speed changes with it (never above it), and the next window reads it afresh
            self.last_request = requested;
            self.measured = self.measured.min(requested.max(1.0));
            self.fresh = true;
        }
        let done = updates.wrapping_sub(self.updates);
        let elapsed = now - self.at;
        if elapsed >= Self::WINDOW {
            // the game's own update rate, whatever the sound does (at 1× too, and while the stretch waits to start), so
            // the stretch starts on the speed the game reaches, not the one asked for (×8 asked, ×3.15 reached on
            // test-box: starting at ×8 put the sound 0.6 s ahead); a window with a stall in it is no measurement
            if done > 0 && done < 1 << 30 && self.quiet < Self::QUIET {
                let sample = (f64::from(done) / Self::UPDATES / elapsed).clamp(*RATES.start(), *RATES.end());
                if self.fresh {
                    self.measured = sample;
                    self.fresh = false;
                } else {
                    self.measured += 0.5 * (sample - self.measured);
                }
            }
            self.at = now;
            self.updates = updates;
            self.quiet = 0.0;
        }
        let stalled = now - self.last_change >= Self::STALL;
        // no reading of the game's speed for this request yet: 1× (the clocks unanchored) until a window gives one
        if (requested - 1.0).abs() < BYPASS_WITHIN || stalled || self.fresh {
            self.anchor = None;
            self.gap = 0.0;
            self.trim = 0.0;
            // the speed measured before a stall stands (the game picks up where it was); the next window starts when
            // the game does
            if stalled {
                self.at = now;
                self.updates = updates;
                self.quiet = 0.0;
            }
            self.rate = 1.0;
            return self.rate;
        }
        // the measured speed as it is (clamping it to the request would clip the readings above and keep those below,
        // a bias); the rate itself is bounded below
        let base = self.measured;
        let dt = (now - self.at_last).clamp(0.0, 0.5);
        self.at_last = now;
        let (u0, m0, _) = match self.anchor {
            Some(a) if a.2 == requested => a,
            _ => {
                let a = (updates, mixed, requested);
                self.anchor = Some(a);
                a
            }
        };
        // the game's clock between updates: the last update's time, plus the time since it at the measured speed (up to
        // one update), so the gap doesn't read in steps of an update (33 ms of game time; 67 ms of wall time at ×0.5)
        let since = ((now - self.last_change) * base).clamp(0.0, 1.0 / Self::UPDATES);
        let game = f64::from(updates.wrapping_sub(u0)) / Self::UPDATES + since;
        self.gap = game - (mixed - m0);
        // above 1×: never slower than 1× (a slow frame isn't a slowdown), never more than the catch-up past the request;
        // below: never faster than 1×, and down as far as the game goes (it can fall behind a slow request too)
        let (lo, hi) = if requested > 1.0 {
            (1.0, requested.min(base.max(1.0)) * (1.0 + Self::OVER))
        } else {
            (base.min(requested) / (1.0 + Self::OVER), 1.0)
        };
        let (lo, hi) = (lo.max(*RATES.start()), hi.min(*RATES.end()));
        let wanted = base + self.trim + self.gap / Self::CATCH_UP;
        // the trim builds only on a small gap (a lasting bias; a large one, a start or a jump, is the catch-up's) and
        // while the rate isn't pinned at a bound in the gap's direction: no windup (it took up a start's error and held
        // the sound 0.2 slow for 16 s after it)
        let pinned = (wanted >= hi && self.gap > 0.0) || (wanted <= lo && self.gap < 0.0);
        if !pinned && self.gap.abs() < Self::TRIM_WITHIN {
            self.trim = (self.trim + self.gap * dt / (Self::CATCH_UP * Self::INTEGRAL)).clamp(-Self::OVER * base, Self::OVER * base);
        }
        self.rate = (base + self.trim + self.gap / Self::CATCH_UP).clamp(lo, hi);
        if (self.rate - 1.0).abs() < BYPASS_WITHIN {
            self.rate = 1.0;
        }
        self.rate
    }
}

/// The mix's stretch: [`Wsola`] at speeds other than 1×, the sound as it is at 1×, switching without a gap (what the
/// stretch holds is flushed into the output at the switch to 1×).
pub struct Stretcher {
    stretch: Box<dyn TimeStretch>,
    active: bool,
    /// The output of one block, reused (reserved for the slowest rate).
    pub out: Vec<f32>,
}

impl std::fmt::Debug for Stretcher {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("Stretcher").field("active", &self.active).field("latency", &self.stretch.latency_frames()).finish()
    }
}

impl Stretcher {
    /// A stretcher for blocks of up to `max_block` frames.
    #[must_use]
    pub fn new(max_block: usize) -> Self {
        #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // a small bound
        let most = (max_block as f64 / RATES.start()) as usize + 4 * MAX_PERIOD;
        // the algorithm: the one place to swap another in
        let stretch: Box<dyn TimeStretch> = Box::new(Wsola::new(max_block));
        Self { stretch, active: false, out: Vec::with_capacity(2 * most) }
    }

    /// The frames a push of `frames` at `rate` puts out now (all of them while it runs; at a start, what is left after
    /// the window it holds back), for the start's check.
    #[must_use]
    #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss, clippy::cast_precision_loss)] // small, >= 0
    pub fn first_push_frames(&self, frames: usize, rate: f64) -> usize {
        if self.active || (rate - 1.0).abs() < BYPASS_WITHIN {
            return frames;
        }
        // what the stretch holds back at its start (its window), the rest stretched (a little less than it puts out)
        (frames.saturating_sub(self.stretch.latency_frames()) as f64 / rate.clamp(*RATES.start(), *RATES.end())) as usize
    }

    /// Stretches `block` at `rate` into [`Stretcher::out`] (cleared first).
    pub fn process(&mut self, block: &[f32], rate: f64) {
        self.out.clear();
        if (rate - 1.0).abs() < BYPASS_WITHIN {
            if self.active {
                self.stretch.flush(block, &mut self.out);
                self.active = false;
            } else {
                self.out.extend_from_slice(block);
            }
        } else {
            self.active = true;
            self.stretch.process(block, rate, &mut self.out);
        }
    }

    /// Whether the last block was stretched.
    #[must_use]
    pub fn active(&self) -> bool {
        self.active
    }

    /// Forgets what the stretch holds (the queue was cleared).
    pub fn reset(&mut self) {
        self.stretch.reset();
        self.active = false;
    }

    /// The stretch's delay now, in frames (0 bypassed).
    #[must_use]
    pub fn latency_frames(&self) -> usize {
        if self.active { self.stretch.latency_frames() } else { 0 }
    }

    /// The input frames the stretch holds now (0 bypassed).
    #[must_use]
    pub fn held_frames(&self) -> usize {
        if self.active { self.stretch.held_frames() } else { 0 }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const BLOCK: usize = 1600;
    const RATE: u32 = crate::platform::AUDIO_RATE;

    /// `seconds` of a stereo sine of `hz`, the right channel at half the level.
    fn sine(hz: f64, seconds: f64) -> Vec<f32> {
        #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
        let n = (seconds * f64::from(RATE)) as usize;
        let mut v = Vec::with_capacity(2 * n);
        for i in 0..n {
            #[allow(clippy::cast_precision_loss, clippy::cast_possible_truncation)]
            let x = (0.5 * (2.0 * std::f64::consts::PI * hz * i as f64 / f64::from(RATE)).sin()) as f32;
            v.push(x);
            v.push(0.5 * x);
        }
        v
    }

    fn run(s: &mut dyn TimeStretch, input: &[f32], rate: f64) -> Vec<f32> {
        let mut out = Vec::with_capacity(input.len() * 5);
        for block in input.chunks(2 * BLOCK) {
            s.process(block, rate, &mut out);
        }
        out
    }

    /// The median frequency of the left channel by its upward zero crossings (interpolated), skipping the ends.
    fn frequency(x: &[f32]) -> f64 {
        let left: Vec<f64> = x.iter().step_by(2).map(|&v| f64::from(v)).collect();
        let mut at = Vec::new();
        for i in 4800..left.len().saturating_sub(4800) {
            if left[i] <= 0.0 && left[i + 1] > 0.0 {
                #[allow(clippy::cast_precision_loss)]
                at.push(i as f64 + left[i] / (left[i] - left[i + 1]));
            }
        }
        let mut f: Vec<f64> = at.windows(9).map(|w| 8.0 * f64::from(RATE) / (w[8] - w[0])).collect();
        f.sort_by(f64::total_cmp);
        f[f.len() / 2]
    }

    /// The spread (standard deviation, in cents) of the 8-period frequency: the warble.
    fn warble(x: &[f32], hz: f64) -> f64 {
        let left: Vec<f64> = x.iter().step_by(2).map(|&v| f64::from(v)).collect();
        let mut at = Vec::new();
        for i in 4800..left.len().saturating_sub(4800) {
            if left[i] <= 0.0 && left[i + 1] > 0.0 {
                #[allow(clippy::cast_precision_loss)]
                at.push(i as f64 + left[i] / (left[i] - left[i + 1]));
            }
        }
        let c: Vec<f64> = at
            .windows(9)
            .map(|w| 1200.0 * (8.0 * f64::from(RATE) / (w[8] - w[0]) / hz).log2())
            .collect();
        #[allow(clippy::cast_precision_loss)]
        let n = c.len() as f64;
        let mean = c.iter().sum::<f64>() / n;
        (c.iter().map(|v| (v - mean).powi(2)).sum::<f64>() / n).sqrt()
    }

    /// The pitch is kept: the splices land a true period on, read to a fraction of a frame, so a steady tone keeps
    /// its frequency to well under a cent (5 cents is about the smallest difference heard between two pure tones)
    /// at every rate, from a low E (82.4 Hz) to 3 kHz. Each run gets enough input for 3 s of output. `--nocapture`
    /// prints the table.
    #[test]
    fn a_sine_keeps_its_frequency_at_every_rate() {
        let mut worst = (0.0_f64, 0.0, 0.0);
        for hz in [82.4, 110.0, 220.0, 440.0, 1000.0, 3000.0] {
            for rate in [0.25, 0.5, 0.75, 1.5, 2.0, 3.0, 4.0, 8.0, 12.0, 16.0] {
                let input = sine(hz, 3.0 * rate + 0.3);
                let out = run(&mut Wsola::new(BLOCK), &input, rate);
                let f = frequency(&out);
                let cents = 1200.0 * (f / hz).log2();
                println!("{hz:6.1} Hz at {rate:4}×: {f:9.3} Hz ({cents:+.3} cents)");
                if cents.abs() > worst.0.abs() {
                    worst = (cents, hz, rate);
                }
            }
        }
        assert!(worst.0.abs() < 0.5, "{} Hz at {}×: {:+.3} cents", worst.1, worst.2, worst.0);
    }

    #[test]
    fn a_steady_tone_does_not_warble() {
        let input = sine(440.0, 3.0);
        for rate in [1.5, 2.0] {
            let w = warble(&run(&mut Wsola::new(BLOCK), &input, rate), 440.0);
            assert!(w < 0.5, "{rate}×: {w:.3} cents");
        }
    }

    #[test]
    fn the_length_scales_with_the_rate() {
        let input = sine(220.0, 4.0);
        let frames = input.len() / 2;
        for rate in [0.25, 0.5, 0.75, 1.25, 1.5, 2.0, 3.0, 4.0, 8.0, 12.0, 16.0] {
            let mut s = Wsola::new(BLOCK);
            let out = run(&mut s, &input, rate);
            #[allow(clippy::cast_precision_loss)]
            let (got, want) = ((out.len() / 2) as f64, frames as f64 / rate);
            // what the stretch still holds is at most its delay
            #[allow(clippy::cast_precision_loss)]
            let held = s.latency_frames() as f64 / rate + f64::from(MAX_PERIOD as u32);
            assert!((got - want).abs() <= held, "{rate}×: {got} frames, want {want:.0} ± {held:.0}");
        }
    }

    #[test]
    fn the_level_is_kept() {
        let input = sine(330.0, 3.0);
        let rms = |x: &[f32]| (x.iter().map(|v| f64::from(*v).powi(2)).sum::<f64>() / x.len() as f64).sqrt();
        let want = rms(&input);
        for rate in [0.5, 1.5, 2.0, 4.0] {
            let out = run(&mut Wsola::new(BLOCK), &input, rate);
            let got = rms(&out[9600..out.len() - 9600]);
            assert!((got / want - 1.0).abs() < 0.03, "{rate}×: rms {got:.4} vs {want:.4}");
        }
    }

    #[test]
    fn the_delay_is_under_30_ms() {
        let ms = 1000.0 * f64::from(Wsola::new(BLOCK).latency_frames() as u32) / f64::from(RATE);
        assert!(ms < 30.0, "{ms} ms");
    }

    /// Lane B318 (speed-16x): the stretch takes every speed the host's clock takes, ×0.25 to ×16 (the carried patch
    /// `docs/upstream/ffx-host-clock-speed-16.patch` raised the clock's range): the mix must follow the game at its top
    /// speed, and never be the one that stops short of it.
    #[test]
    fn the_rates_go_up_to_the_clocks_top_speed() {
        assert_eq!((RATES.start(), RATES.end()), (ffx_host::clock::SPEEDS.start(), ffx_host::clock::SPEEDS.end()));
        assert_eq!(RATES, 0.25..=16.0);
    }

    #[test]
    fn nothing_grows_after_the_first_blocks() {
        // the buffers are reserved for the largest block: a run never reallocates them
        let input = sine(180.0, 5.0);
        for rate in [0.25, 2.0, 8.0, 16.0] {
            let mut s = Wsola::new(BLOCK);
            let (cap_in, cap_down) = (s.input.capacity(), s.down.capacity());
            let mut out = run(&mut s, &input, rate);
            // the switch to 1× takes the next block in as well
            s.flush(&input[..2 * BLOCK], &mut out);
            assert_eq!((s.input.capacity(), s.down.capacity()), (cap_in, cap_down), "{rate}×");
        }
    }

    #[test]
    fn a_flush_hands_back_what_is_held() {
        let input = sine(220.0, 1.0);
        let mut s = Wsola::new(BLOCK);
        let mut out = run(&mut s, &input, 1.5);
        assert!(s.frames() > 0);
        let before = out.len();
        s.flush(&[], &mut out);
        assert!(out.len() > before, "the held frames come out");
        assert!(s.frames() == 0 && s.copy_left == 0 && s.phase == 0.0);
    }

    /// Renders a file for listening, through the mix's own blocks: `FFXU_STRETCH_IN` (raw interleaved stereo f32
    /// at 48 kHz), `FFXU_STRETCH_RATE`, `FFXU_STRETCH_OUT` (the same format). Not a check: run it by name with
    /// `--ignored`.
    #[test]
    #[ignore = "a tool: renders FFXU_STRETCH_IN at FFXU_STRETCH_RATE to FFXU_STRETCH_OUT"]
    fn render_for_listening() {
        let var = |name: &str| std::env::var(name).unwrap_or_else(|_| panic!("{name} not set"));
        let bytes = std::fs::read(var("FFXU_STRETCH_IN")).expect("input");
        let input: Vec<f32> = bytes.as_chunks::<4>().0.iter().map(|b| f32::from_le_bytes(*b)).collect();
        let rate: f64 = var("FFXU_STRETCH_RATE").parse().expect("rate");
        let mut s = Stretcher::new(BLOCK);
        let mut out = Vec::with_capacity(input.len() * 5);
        let started = std::time::Instant::now();
        let mut worst = std::time::Duration::ZERO;
        for block in input.chunks(2 * BLOCK) {
            let t = std::time::Instant::now();
            s.process(block, rate);
            worst = worst.max(t.elapsed());
            out.extend_from_slice(&s.out);
        }
        let took = started.elapsed();
        let bytes: Vec<u8> = out.iter().flat_map(|v| v.to_le_bytes()).collect();
        std::fs::write(var("FFXU_STRETCH_OUT"), bytes).expect("output");
        #[allow(clippy::cast_precision_loss)]
        let blocks = input.len().div_ceil(2 * BLOCK) as f64;
        println!(
            "{rate}×: {} -> {} frames, {:.1} µs a block on average, {:.1} µs at most",
            input.len() / 2,
            out.len() / 2,
            took.as_secs_f64() * 1e6 / blocks,
            worst.as_secs_f64() * 1e6
        );
    }

    /// The mix in a loop with the game: blocks of 1,600 frames go in as fast as the queue drains at the rate (every
    /// `BLOCK / 48000 / rate` wall seconds), while the game makes `ups` updates a second (with jitter: one wall second in
    /// `jitter` is a frame that came late). Returns the last rate, the mean rates of the sound and of the game over the
    /// last `tail` seconds (mixed seconds and game seconds over wall seconds), and the largest gap between the game's
    /// clock and the sound's after the first two seconds, in wall seconds (the gap in game time over the rate: what
    /// is seen and heard).
    fn closed_loop(
        g: &mut GameRate,
        requested: f64,
        ups: impl Fn(f64) -> f64,
        seconds: f64,
        tail: f64,
    ) -> (f64, f64, f64, f64) {
        let (mut now, mut mixed, mut rate, mut game, mut worst) = (0.0, 0.0, 1.0, 0.0_f64, 0.0_f64);
        let mut marks = Vec::new();
        while now < seconds {
            #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
            let updates = game as u32;
            rate = g.observe(requested, updates, mixed, now);
            mixed += f64::from(BLOCK as u32) / f64::from(RATE);
            let dt = f64::from(BLOCK as u32) / f64::from(RATE) / rate;
            game += ups(now) * dt;
            now += dt;
            if now > 2.0 {
                worst = worst.max(g.gap().abs() / rate);
            }
            marks.push((now, mixed, game / 30.0));
        }
        let from = marks.iter().find(|m| m.0 >= seconds - tail).copied().unwrap_or_default();
        let last = marks.last().copied().unwrap_or_default();
        let wall = last.0 - from.0;
        (rate, (last.1 - from.1) / wall, (last.2 - from.2) / wall, worst)
    }

    /// The game at exactly the requested speed, and the sound over a long run: its mean rate is the game's and the
    /// gap between the two clocks stays a few hundredths of a second (the open loop ran 2–3 % slow on test-box: 1.6 s a
    /// minute at ×1.5).
    #[test]
    fn over_a_long_run_the_sound_keeps_the_games_time() {
        for requested in [1.5, 2.0, 4.0, 0.5] {
            // the game's frames: a late one now and then (an update every 1/30 s of game time, on 60 Hz frames)
            let ups = |t: f64| requested * 30.0 * if (t * 7.0).fract() < 0.1 { 0.6 } else { 1.04 };
            let mut g = GameRate::default();
            let (_, mean, want, worst) = closed_loop(&mut g, requested, ups, 120.0, 60.0);
            println!("×{requested}: last minute, sound {mean:.4}× and game {want:.4}×; largest gap {:.1} ms", worst * 1000.0);
            assert!((mean / want - 1.0).abs() < 0.002, "×{requested}: {mean:.4} vs {want:.4}");
            // within the brief's 45 ms; slower than 1×, one update and a little (the game's clock reads no finer: an
            // update every 67 ms at ×0.5)
            let bound = 0.045_f64.max(1.0 / (GameRate::UPDATES * requested) + 0.02);
            assert!(worst < bound, "×{requested}: gap {:.1} ms", worst * 1000.0);
        }
    }

    /// Updates that arrive in bursts (two in one frame, then none) bias any speed read from them; the loop's trim takes
    /// the bias up, so the gap doesn't stand where the bias and the catch-up balance.
    #[test]
    fn a_biased_reading_leaves_no_standing_gap() {
        for requested in [1.5, 2.0] {
            // the game runs at the request, but its updates come late at the start of each second: the reading lags
            let ups = |t: f64| requested * 30.0 * if t.fract() < 0.3 { 0.5 } else { 1.0 + 0.15 / 0.7 };
            let mut g = GameRate::default();
            let (mut now, mut mixed, mut game, mut late) = (0.0, 0.0, 0.0_f64, Vec::new());
            while now < 60.0 {
                #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
                let rate = g.observe(requested, game as u32, mixed, now);
                mixed += f64::from(BLOCK as u32) / f64::from(RATE);
                let dt = f64::from(BLOCK as u32) / f64::from(RATE) / rate;
                game += ups(now) * dt;
                now += dt;
                if now > 40.0 {
                    late.push(g.gap() / rate);
                }
            }
            #[allow(clippy::cast_precision_loss)]
            let mean = late.iter().sum::<f64>() / late.len() as f64;
            println!("×{requested}: mean gap over the last 20 s {:.1} ms", mean * 1000.0);
            // no standing gap: well inside the brief's 45 ms on average (what is left is the update's quantum, half an
            // update to one: 11-22 ms at ×1.5, 8-17 ms at ×2, and the bursts' ripple)
            assert!(mean.abs() < 0.025, "×{requested}: {:.1} ms", mean * 1000.0);
        }
    }

    #[test]
    fn the_game_rate_follows_the_updates_and_never_exceeds_the_request_by_more_than_the_catch_up() {
        // asked for 2×, the game manages 45 updates a second (1.5×)
        let (rate, mean, _, _) = closed_loop(&mut GameRate::default(), 2.0, |_| 45.0, 20.0, 5.0);
        assert!((mean - 1.5).abs() < 0.01 && (rate - 1.5).abs() < 0.05, "{rate} {mean}");
        // the game manages more than asked: the sound at most the catch-up past the request
        let (rate, mean, _, _) = closed_loop(&mut GameRate::default(), 2.0, |_| 75.0, 20.0, 5.0);
        assert!(rate <= 2.0 * (1.0 + GameRate::OVER) + 1e-9 && mean > 1.99, "{rate} {mean}");
    }

    #[test]
    fn at_1x_and_while_the_updates_stall_the_rate_is_exactly_1() {
        let mut g = GameRate::default();
        for i in 0..120u32 {
            let now = f64::from(i) / 60.0;
            assert_eq!(g.observe(1.0, i / 2, now, now), 1.0);
        }
        let mut g = GameRate::default();
        let mut updates = 0;
        let mut mixed = 0.0;
        for i in 0..120u32 {
            updates = i;
            mixed += 2.0 / 60.0;
            let _ = g.observe(2.0, updates, mixed, f64::from(i) / 60.0);
        }
        assert!(g.observe(2.0, updates, mixed, 2.0) > 1.5);
        // paused: no update for 0.25 s
        assert_eq!(g.observe(2.0, updates, mixed, 2.3), 1.0);
        assert!(g.gap().abs() < f64::EPSILON, "the clocks start again");
        // and back
        let mut rate = 1.0;
        for i in 0..60u32 {
            mixed += rate / 60.0;
            rate = g.observe(2.0, updates + 2 * i, mixed, 2.3 + f64::from(i) / 60.0);
        }
        assert!(rate > 1.8, "{rate}");
    }

    /// A stall in play (a load, a menu: no update for 0.4 s) at ×2: the sound plays at 1× meanwhile, and after it the
    /// sound picks up the game's time again without lagging (the windows don't carry the stall into the speed).
    #[test]
    fn after_a_stall_the_sound_keeps_up_at_once() {
        let mut g = GameRate::default();
        let (mut now, mut mixed, mut game, mut worst) = (0.0, 0.0, 0.0_f64, 0.0_f64);
        while now < 12.0 {
            let stalled = (5.0..5.4).contains(&now);
            #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
            let rate = g.observe(2.0, game as u32, mixed, now);
            mixed += f64::from(BLOCK as u32) / f64::from(RATE);
            let dt = f64::from(BLOCK as u32) / f64::from(RATE) / rate;
            if !stalled {
                game += 60.0 * dt;
            }
            now += dt;
            if now > 6.0 {
                worst = worst.max(g.gap().abs() / rate);
            }
        }
        assert!(worst < 0.045, "{:.1} ms after the stall", worst * 1000.0);
    }

    /// A stall is the time since the last update, wherever the windows fall: at ×2, one update just after a window
    /// opens and then none, the sound goes back to 1× [`GameRate::STALL`] after that update (the review: it took up to a
    /// window more, while the sound kept stretching against a stopped game).
    #[test]
    fn a_stall_counts_from_the_last_update() {
        let mut g = GameRate::default();
        let block = f64::from(BLOCK as u32) / f64::from(RATE) / 2.0;
        let (mut now, mut mixed) = (0.0, 0.0);
        let mut updates = 0u32;
        // steady ×2 for 3 s
        while now < 3.0 {
            #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
            {
                updates = (now * 60.0) as u32;
            }
            let _ = g.observe(2.0, updates, mixed, now);
            mixed += 2.0 * block;
            now += block;
        }
        // one update more, then none
        updates += 1;
        let last = now;
        let mut back = None;
        while now < last + 1.0 {
            if g.observe(2.0, updates, mixed, now) == 1.0 && back.is_none() {
                back = Some(now - last);
            }
            mixed += block;
            now += block;
        }
        let back = back.expect("the sound goes back to 1×");
        assert!(back < GameRate::STALL + 2.0 * block, "back to 1× {:.0} ms after the last update", back * 1000.0);
    }

    /// Between two updates the game's clock moves on at the measured speed (up to one update), so the gap doesn't read
    /// in steps of an update.
    #[test]
    fn between_updates_the_games_clock_moves_on() {
        let mut g = GameRate::default();
        let (mut now, mut mixed) = (0.0, 0.0);
        let dt = 1.0 / 600.0;
        let mut gaps = Vec::new();
        while now < 4.0 {
            #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
            let updates = (now * 60.0) as u32;
            let rate = g.observe(2.0, updates, mixed, now);
            if now > 3.0 {
                gaps.push(g.gap());
            }
            mixed += rate * dt;
            now += dt;
        }
        // with the clock held at the last update the gap saws by a whole update (33 ms of game time) between them
        let (lo, hi) = gaps.iter().fold((f64::MAX, f64::MIN), |(a, b), &x| (a.min(x), b.max(x)));
        assert!(hi - lo < 0.5 / GameRate::UPDATES, "the gap saws by {:.1} ms", (hi - lo) * 1000.0);
    }

    /// The host can't keep up: asked for ×8, the game reaches about ×3.15 (test-box, 2026-12-04: field ×4 and ×8 both
    /// ×3.15), in uneven updates (a fast frame and a slow one). The sound follows the reached speed within the brief's
    /// 45 ms.
    #[test]
    fn a_game_short_of_its_request_keeps_the_sound_within_45_ms() {
        for requested in [4.0, 8.0, 16.0] {
            // about 95 updates a second, in bursts: a frame of 3 updates, then one of 1 (the host's own pacing)
            let ups = |t: f64| 94.5 * if (t * 15.0).fract() < 0.5 { 1.5 } else { 0.5 };
            let mut g = GameRate::default();
            let (_, mean, want, worst) = closed_loop(&mut g, requested, ups, 30.0, 10.0);
            println!("×{requested} reaching ×3.15: sound {mean:.3}×, game {want:.3}×, largest gap {:.1} ms", worst * 1000.0);
            assert!((mean / want - 1.0).abs() < 0.01, "×{requested}: {mean:.4} vs {want:.4}");
            assert!(worst < 0.045, "×{requested}: gap {:.1} ms", worst * 1000.0);
        }
    }

    /// A movie at ×1.5 and ×2 (test-box, 2026-12-04, round 5): the host can't hold the speed, which jumps between about
    /// ×1.15 and the request every second or two (17 to 24 updates a half second at ×1.5), in frames of two updates.
    /// The game's clock is the picture's (the movie follows the updates), so the sound must follow those jumps within
    /// the brief's 45 ms: the loop held the ceiling at the measured speed and caught up over 2 s, and the lip-sync
    /// swung by 114 ms (×1.5) and 279 ms (×2).
    #[test]
    #[ignore = "B18's open blocker: the loop reaches 200 ms here (test-box: 114 ms at ×1.5, 279 ms at ×2); the target"]
    fn a_movie_whose_speed_jumps_keeps_the_sound_within_45_ms() {
        for requested in [1.5_f64, 2.0] {
            let low = 1.15;
            // phases of 0.6 to 2.3 s, alternating slow and full speed; frames of two updates at ~22 frames a second
            let phase = |t: f64| {
                let mut at = 0.0;
                let mut k = 0u32;
                loop {
                    let len = 0.6 + f64::from((k * 7 + 3) % 6) * 0.35;
                    if t < at + len {
                        return if k.is_multiple_of(2) { requested } else { low };
                    }
                    at += len;
                    k += 1;
                }
            };
            let ups = |t: f64| 30.0 * phase(t) * if (t * 22.0).fract() < 0.5 { 2.0 } else { 0.0 };
            let mut g = GameRate::default();
            let (_, mean, want, worst) = closed_loop(&mut g, requested, ups, 40.0, 30.0);
            println!("movie ×{requested}: sound {mean:.3}×, game {want:.3}×, largest gap {:.1} ms", worst * 1000.0);
            assert!((mean / want - 1.0).abs() < 0.01, "×{requested}: {mean:.4} vs {want:.4}");
            assert!(worst < 0.045, "×{requested}: gap {:.1} ms", worst * 1000.0);
        }
    }

    #[test]
    fn a_slow_request_follows_the_updates_down_to_the_request() {
        let (rate, mean, _, _) = closed_loop(&mut GameRate::default(), 0.5, |_| 15.0, 20.0, 5.0);
        assert!((mean - 0.5).abs() < 0.01 && (rate - 0.5).abs() < 0.05, "{rate} {mean}");
    }

    /// Exactly 1× through the stretch itself (the [`Stretcher`] bypasses it before): the sound as it is, and a later
    /// rate still stretches (the review: a splice's copy length was infinite, and the stretch stuck).
    #[test]
    fn the_stretch_itself_at_exactly_1x_passes_the_sound_and_carries_on() {
        let input = sine(220.0, 1.0);
        let mut w = Wsola::new(BLOCK);
        let at_1 = run(&mut w, &input, 1.0);
        assert!(at_1.iter().all(|x| x.is_finite()));
        let held = w.held_frames();
        assert_eq!(at_1.len() / 2 + held, input.len() / 2, "every frame out or held, none added");
        assert!(at_1.iter().zip(&input).all(|(a, b)| (a - b).abs() < 1e-6), "as it is");
        let at_2 = run(&mut w, &input, 2.0);
        #[allow(clippy::cast_precision_loss)]
        let ratio = (at_2.len() / 2) as f64 / (input.len() / 2) as f64;
        assert!((ratio - 0.5).abs() < 0.05, "×2 after ×1: {ratio:.3}");
    }

    #[test]
    fn the_stretcher_bypasses_at_1x_and_switches_back_without_losing_frames() {
        let input = sine(220.0, 2.0);
        let mut s = Stretcher::new(BLOCK);
        let mut total = 0;
        let blocks: Vec<&[f32]> = input.chunks(2 * BLOCK).collect();
        for (i, b) in blocks.iter().enumerate() {
            let rate = if i < 10 { 1.0 } else if i < 40 { 2.0 } else { 1.0 };
            s.process(b, rate);
            if i < 10 {
                assert_eq!(&s.out[..], *b, "bypassed exactly");
            }
            total += s.out.len() / 2;
        }
        // 10 + 20 blocks at 1×, 30 at 2×: 45 blocks' worth, all the held frames handed back at the switch
        let want = (10 + 20) * BLOCK + 30 * BLOCK / 2;
        #[allow(clippy::cast_possible_wrap)]
        let off = total as i64 - want as i64;
        assert!(off.unsigned_abs() <= MAX_PERIOD as u64, "{total} vs {want}");
        assert_eq!(s.latency_frames(), 0);
    }

    /// A stall in play at ×2 (the updates stop for a quarter second, the sound goes to 1× and back): every switch, off
    /// and on, is continuous. No sample steps further than the tone itself does (a click), and no stretch of the tone
    /// changes pitch (a jump).
    #[test]
    fn stalls_switch_the_stretch_off_and_on_without_a_click_or_a_pitch_jump() {
        for hz in [440.0, 3000.0] {
            let input = sine(hz, 6.0);
            let mut s = Stretcher::new(BLOCK);
            let mut out = Vec::new();
            for (i, b) in input.chunks(2 * BLOCK).enumerate() {
                // 7 blocks stretched, 3 not, over and over (and odd rates, so the input position is fractional)
                let rate = if i % 10 < 7 { [2.0, 1.5, 1.93][i / 10 % 3] } else { 1.0 };
                s.process(b, rate);
                out.extend_from_slice(&s.out);
            }
            let left: Vec<f64> = out.iter().step_by(2).map(|&v| f64::from(v)).collect();
            // the tone's own largest second difference: 0.5 (2π f / rate)²
            let clean = 0.5 * (2.0 * std::f64::consts::PI * hz / f64::from(RATE)).powi(2);
            let (mut worst, mut at) = (0.0_f64, 0);
            for i in 1..left.len() - 1 {
                let d2 = (left[i + 1] - 2.0 * left[i] + left[i - 1]).abs();
                if d2 > worst {
                    (worst, at) = (d2, i);
                }
            }
            assert!(worst < 1.5 * clean, "{hz} Hz: a step of {worst:.5} at frame {at} (the tone's own {clean:.5})");
            assert!(warble(&out, hz) < 0.5, "{hz} Hz: {:.3} cents", warble(&out, hz));
        }
    }

    #[test]
    fn the_stretcher_never_grows_its_output() {
        let input = sine(150.0, 4.0);
        let mut s = Stretcher::new(BLOCK);
        let cap = s.out.capacity();
        for (i, b) in input.chunks(2 * BLOCK).enumerate() {
            s.process(b, [0.25, 0.5, 1.0, 2.0, 8.0, 12.0, 16.0, 20.0][i % 8]);
            assert!(s.out.iter().all(|x| x.is_finite()), "block {i}");
        }
        assert_eq!(s.out.capacity(), cap);
    }

    /// Lane B318 review: stretching voices/effects at ×12, ×16 and above-range (clamped to ×16) produces finite,
    /// bounded samples, scales length accurately, flushes cleanly back to 1×, and never reallocates.
    #[test]
    #[allow(clippy::cast_precision_loss)]
    fn stretching_at_12x_and_16x_is_finite_bounded_and_flushes_cleanly() {
        let input = sine(220.0, 4.0);
        let in_frames = input.len() / 2;
        for (rate, effective) in [(12.0, 12.0), (16.0, 16.0), (20.0, 16.0)] {
            let mut s = Stretcher::new(BLOCK);
            let cap = s.out.capacity();
            let mut out_frames = 0usize;
            for b in input.chunks(2 * BLOCK) {
                s.process(b, rate);
                assert!(s.out.iter().all(|x| x.is_finite() && x.abs() <= 1.2), "×{rate}: bad sample");
                out_frames += s.out.len() / 2;
            }
            // flush back to 1× with a trailing block
            let tail = &input[..2 * BLOCK];
            s.process(tail, 1.0);
            assert!(s.out.iter().all(|x| x.is_finite() && x.abs() <= 1.2), "×{rate}: bad flush sample");
            assert!(!s.active());
            assert_eq!(s.out.capacity(), cap, "×{rate}: output buffer grew");
            let want = in_frames as f64 / effective;
            let tol = (2 * MAX_PERIOD) as f64;
            assert!((out_frames as f64 - want).abs() <= tol, "×{rate}: {out_frames} vs {want:.0} ± {tol:.0}");
        }
    }
}
