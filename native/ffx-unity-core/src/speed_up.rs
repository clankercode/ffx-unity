// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B351, sins-speed).

//! Game speed above ×1 folds the game's due ticks in every room, as the PC port's booster does (the owner,
//! 2026-12-14, inside Sin's `sins02`: "game speed doesn't affect this room. (still works in battle)").
//!
//! FFXU's game speed runs the host's clock faster (`Game::set_speed`, `ffx_host::clock`). The game's frame sync
//! (`Sg_FrameSync`, `0x00821e80`) then sees 2 or more frames due per update and runs them as one tick of that many
//! frames, but only when `Sg_CanSpeedUp` (`0x0081fd30`, `ffx_sg::state::bridge::can_speed_up`) says yes. Otherwise it
//! holds one frame per update, so the room runs at the update rate whatever the speed: ~19-30 ticks/s at ×1, ×2 and ×4
//! alike (test-box, devsave 109 in `sins02`: 155/152/149 updates, every one refused).
//!
//! `Sg_CanSpeedUp` answers yes at once while the PC port's booster is on (`SpdCtrl_IsSpeedingUp`, `0x006f7330`): its
//! refusals only ever applied to the PS2's own catch-up, and the booster skips every one of them. FFXU's speed is not
//! the booster, so the refusals stayed. This chain gives the booster's answer while the clock runs above ×1: yes. The
//! booster's own exclusions (its maps, its timed magic) are FFXU mini-game holds (`crate::minigame`), which put the
//! clock back to ×1 first, so they keep the game's answer. At ×1 and below the game's answer stands.
//!
//! The refusals, in the original's order ([`refusal`]; census in the tests): a video without the movie's camera,
//! five battle magics anywhere and three on map 0xd0 (`stbv01`), nine story points (a map, a level, a scenario flag,
//! battle or not: the eight levels of [`STORY_LEVELS`] and one rule for three maps of the Mi'ihen Highroad), the movie
//! fade, eight levels while the player has control (`getUCStatus`: Kilika's woods, inside Sin,
//! Gagazet's gate, Guadosalam, Mushroom Rock, the Sanubia desert, Besaid's beach path), and three effect buffers
//! (`opu_mdc_break`'s shatter slots).
//!
//! Each change of the game's refusal (its reason and level) is logged once: `ffxu speed-up: ...`.
//! `FFXU_SPEED_UP_REFUSALS=1` (the player's `--speed-up-refusals`) keeps the game's answer at every speed (the "before"
//! of an A/B).
//!
//! **The fold's size** (lane B443, the owner's dome06 report: "when running through yunalesca fight at high speed, some
//! of the animations look much framier instead of smooth and sped up"). `Sg_FrameSync` folds the frames due since the
//! last update, up to its own cap of 0.3 s (9 ticks). In a heavy battle the host's time for one update grows with the
//! ticks folded into it (test-box, Yunalesca: about 11-16 ms a tick), so a slow update leaves more ticks due for the next:
//! at ×2 and ×4 every update ran 7-9 ticks and only 7-9 updates came a second. FFXU draws the moments between two
//! updates by blending them, and 0.25 s apart a blend is a straight line where the game moved in an arc or turned back:
//! the poses look stepped even though nothing holds still. Folding more ticks into one update buys almost no speed
//! there (the box ran about 61 ticks a second at ×2 and at ×4 alike). So above ×1 the frame's `dt` is capped
//! ([`fold_cap`]) so one update's predicted host work stays within [`FOLD_BUDGET`]: the per-tick cost is learned from
//! the updates that folded ([`Fold`]), timed around `updateFFX` itself (its own work, never the drawing or the frame
//! pacing between updates: a cost taken from the gap between updates grows as the fold shrinks and talked the cap down
//! to 2, ×4 running at ×1.5), never fewer than 2 ticks, never more than the game's 9. A light room never
//! reaches the cap (Garuda at ×4: 1.4 ticks an update). `FFXU_SPEED_FOLD` (the player's `--speed-fold=`) is `auto`
//! (the default), `off` (the game's 9, the "before"), or a fixed number of ticks.

use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Instant;

use ffx_bridge::Mem;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

/// `Sg_CanSpeedUp()` (cdecl) -> 0 or 1.
pub const CAN_SPEED_UP: u32 = 0x0081_fd30;

/// Its callees (`ffx_sg::state::bridge`), each a cdecl getter without arguments.
const MAGIC_ID: u32 = 0x009d_a3b0;
const LEVEL_NAME_HASH: u32 = 0x0064_1da0;
const GET_SCENERIO_FLAG: u32 = 0x0078_7360;
const BATTLE_CHECK: u32 = 0x0078_0c90;
const VIDEO_PLAYING: u32 = 0x0064_1cf0;
const MOVIE_HAVE_CAMERA: u32 = 0x0076_efc0;
const GET_UC_STATUS: u32 = 0x0082_2460;
const GET_INTER_VALEFOR: u32 = 0x0078_7340;
const WINDOWS_BUSY: u32 = 0x0086_c8b0;
/// Its globals: the frame wait by time, the map, the movie fade, the effect buffers.
const WAIT_BY_TIME: u32 = 0x0112_a00c;
const CURRENT_MAP: u32 = 0x012f_bc40;
const MOVIE_FADING: u32 = 0x0134_0824;
const SPEED_UP_BLOCKS: [u32; 3] = [0x012f_20a4, 0x012f_20a8, 0x012f_20ac];

/// The levels (`graphicLevelGetNameHash`) that refuse while the player has control (`getUCStatus`), with their rooms
/// (from the game's own `level name:` / `level name hash:` log lines).
pub const CONTROL_LEVELS: [(u32, &str); 8] = [
    (0x1b84, "klyt00"),
    (0x01f7, "sins02"),
    (0x1899, "mtgz00"),
    (0x1d21, "guad00"),
    (0x0c04, "kino02"),
    (0x1e48, "bika04"),
    (0x0bae, "bsil01"),
    (0x1c45, "guad06"),
];

/// The levels the story points compare with (`Sg_CanSpeedUp`'s level hashes outside [`CONTROL_LEVELS`]), with their
/// rooms (each `hashU("/map/AREA/ROOM/")`; the tests hash the names). The other story points go by map alone:
/// 0x5f/0x78/0x7f are `mihn00`/`mihn07`/`mihn08` (scenario flag 0x2de, the Mi'ihen Highroad), 0xa4 is `maca00`'s map.
pub const STORY_LEVELS: [(u32, &str); 8] = [
    (0x1cd6, "maca00"),
    (0x056d, "mihn06"),
    (0x24f9, "bsvr00"),
    // Sin's interior, the dream's end: refuses while a window is busy (`Atel_WindowsBusy` 2) outside battle
    (0x1b4f, "sins07"),
    (0x07b4, "ssbt03"),
    (0x1c99, "lmyt01"),
    (0x01ca, "stbv01"),
    // the Liki's deck (Sinspawn Echuilles): refuses in battle while no magic plays
    (0x06e1, "slik02"),
];

/// The room of a level hash the refusals name, if any.
#[must_use]
pub fn room(hash: u32) -> Option<&'static str> {
    CONTROL_LEVELS.iter().chain(&STORY_LEVELS).find(|&&(h, _)| h == hash).map(|&(_, r)| r)
}

/// Why the game refuses to fold ticks (in the original's order), or [`Refusal::None`].
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Refusal {
    None,
    /// A video plays without the movie's camera (nor a timed frame wait).
    Video,
    /// One of the battle magics that keep one frame per update.
    Magic(u32),
    /// A story point: a map, level, scenario flag and battle state the original lists.
    Story,
    /// The movie fades.
    MovieFade,
    /// One of [`CONTROL_LEVELS`] while the player has control.
    Control,
    /// One of the three effect buffers is in use.
    EffectBuffer,
}

impl Refusal {
    fn name(self) -> &'static str {
        match self {
            Self::None => "none",
            Self::Video => "a video without the movie's camera",
            Self::Magic(_) => "a battle magic",
            Self::Story => "a story point",
            Self::MovieFade => "the movie fade",
            Self::Control => "the player's control in a listed level",
            Self::EffectBuffer => "a shatter effect's buffer",
        }
    }
}

/// What `Sg_CanSpeedUp` reads, in its order.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Inputs {
    pub magic: u32,
    pub hash: u32,
    pub flag: u16,
    pub battle: u32,
    pub video: u32,
    pub movie_camera: bool,
    pub uc: u32,
    /// `getInterValefor`'s byte (bits 2 and 7 are read).
    pub valefor: u32,
    pub busy: u32,
    pub map: u32,
    pub movie_fading: u32,
    pub blocks: [u32; 3],
}

/// The game's refusal for `i` with the booster off: the decision of `Sg_CanSpeedUp` after its booster check, in the
/// original's order (`ffx_sg::state::bridge::can_speed_up`; the tests run both on the same inputs).
#[must_use]
pub fn refusal(i: &Inputs) -> Refusal {
    if i.video != 0 && !i.movie_camera {
        return Refusal::Video;
    }
    if matches!(i.magic, 0x14a | 0x14c | 0x17d) && i.map == 0xd0 {
        return Refusal::Magic(i.magic);
    }
    if matches!(i.magic, 0x132 | 0xa9 | 0x1b5 | 0x1b6 | 0xcd) {
        return Refusal::Magic(i.magic);
    }
    if i.map == 0xa4 {
        if i.hash == 0x1cd6 && i.flag == 0x5be {
            return Refusal::Story;
        }
    } else {
        if matches!(i.map, 0x5f | 0x78 | 0x7f) && i.battle == 0 && i.flag == 0x2de {
            return Refusal::Story;
        }
        if i.map == 0x3b && i.hash == 0x56d && i.battle == 0 && i.flag == 0x309 {
            return Refusal::Story;
        }
    }
    if i.movie_fading != 0 {
        return Refusal::MovieFade;
    }
    let story = match i.hash {
        0x24f9 => {
            if i.valefor & 4 != 0 && i.valefor & 0x80 == 0 {
                return Refusal::Story;
            }
            None
        }
        0x1b4f if i.busy == 2 => Some(i.battle == 0),
        0x7b4 if i.flag == 0xc3f => Some(i.battle == 0),
        _ => None,
    };
    let blocked = match story {
        Some(blocked) => blocked,
        None if i.battle == 0 && i.hash == 0x1c99 => true,
        None if i.hash == 0x1ca => i.flag == 0xb68,
        None => i.hash == 0x6e1 && i.battle != 0 && i.magic == u32::MAX,
    };
    if blocked {
        return Refusal::Story;
    }
    if i.uc != 0 && CONTROL_LEVELS.iter().any(|&(h, _)| h == i.hash) {
        return Refusal::Control;
    }
    if i.blocks.iter().any(|&b| b != 0) {
        return Refusal::EffectBuffer;
    }
    Refusal::None
}

/// The answer FFXU gives for the game's `original` at clock speed `speed`: yes above ×1 (the booster's), else the
/// game's own; `keep` (`FFXU_SPEED_UP_REFUSALS=1`) keeps the game's at every speed.
#[must_use]
pub fn answer(original: u32, speed: f64, keep: bool) -> u32 {
    if !keep && speed > 1.0 {
        1
    } else {
        original
    }
}

static KEEP: AtomicBool = AtomicBool::new(false);
/// The last refusal logged: (reason, level hash, overridden).
static LAST: Mutex<Option<(Refusal, u32, bool)>> = Mutex::new(None);

/// Chains `Sg_CanSpeedUp`.
pub fn register(table: &mut Table) {
    KEEP.store(
        std::env::var_os("FFXU_SPEED_UP_REFUSALS").is_some_and(|v| v == "1"),
        Ordering::Relaxed,
    );
    if let Ok(mut l) = LAST.lock() {
        *l = None;
    }
    assert!(table.chain(CAN_SPEED_UP, Link::Rust(can_speed_up)));
    let mode = FoldMode::parse(std::env::var("FFXU_SPEED_FOLD").ok().as_deref());
    if let Ok(mut f) = FOLD.lock() {
        let mut fold = Fold::new(mode);
        fold.report = std::env::var_os("FFXU_SPEED_FOLD").is_some();
        *f = Some(fold);
    }
    assert!(table.chain(FRAME_SYNC, Link::Rust(frame_sync)));
    assert!(table.chain(UPDATE_FFX, Link::Rust(update_ffx)));
}

/// `updateFFX()` (`0x00822840`): runs `Sg_MainLoop` once per tick of the frame's fold (`Sg_FrameSync` inside it).
pub const UPDATE_FFX: u32 = 0x0082_2840;

/// `Sg_FrameSync(dt)` (`0x00821e80`, cdecl; `dt` the frame's seconds as `f32`, capped there at 0.3 s = 9 ticks).
pub const FRAME_SYNC: u32 = 0x0082_1e80;
/// `g_VoiceHold`: the ticks left in this frame's fold (0 at a frame's first `Sg_FrameSync`).
const FS_VOICE_HOLD: u32 = 0x012f_b808;
/// `g_SyncOn`: a voice-synced cut scene (its ticks follow the sync clock, never capped here).
const FS_SYNC_ON: u32 = 0x012f_b8a0;
/// The game's own cap on one fold, in ticks (0.3 s at 30 ticks a second).
pub const MOST_TICKS: f64 = 9.0;
/// The fewest ticks a capped fold keeps: at ×2 a host that keeps up folds 2.
pub const LEAST_TICKS: f64 = 2.0;
/// One update's own host time (`updateFFX`) the fold aims to stay within, in seconds: with the drawing between
/// updates, about 12-15 updates a second on a box that can't keep up.
pub const FOLD_BUDGET: f64 = 0.06;

/// How the fold is sized above ×1 (`FFXU_SPEED_FOLD`).
#[derive(Debug, Clone, Copy, PartialEq)]
pub enum FoldMode {
    /// The game's own cap (9 ticks): the "before".
    Off,
    /// A fixed cap in ticks (2 to 9).
    Fixed(f64),
    /// Learned from the host's time per tick ([`fold_cap`]).
    Auto,
}

impl FoldMode {
    /// `off`, a number of ticks (clamped to 2..=9) or anything else: `Auto`.
    #[must_use]
    pub fn parse(v: Option<&str>) -> Self {
        match v.map(str::trim) {
            Some("off" | "0") => Self::Off,
            Some(n) => n
                .parse::<f64>()
                .ok()
                .filter(|t| t.is_finite())
                .map_or(Self::Auto, |t| Self::Fixed(t.clamp(LEAST_TICKS, MOST_TICKS))),
            None => Self::Auto,
        }
    }
}

/// The most ticks one update may fold when a tick costs `per_tick` seconds of host time: as many as fit in `budget`,
/// 2 to 9 (9 while the cost is not known).
#[must_use]
pub fn fold_cap(per_tick: f64, budget: f64) -> f64 {
    if !per_tick.is_finite() || per_tick <= 0.0 {
        return MOST_TICKS;
    }
    (budget / per_tick).floor().clamp(LEAST_TICKS, MOST_TICKS)
}

/// How far past a whole tick the learned room must go before an auto cap moves, in ticks: a cost that sits on a
/// boundary (test-box's save 7 at ×4: 6.4-6.9 ms a tick, 60 ms / 6.65 ≈ 9.0) keeps its cap instead of flipping 8/9.
pub const FOLD_HYSTERESIS: f64 = 0.25;

/// The auto cap after one more update: [`fold_cap`]'s, but `cap` stays while the room (`budget / per_tick`) is
/// within [`FOLD_HYSTERESIS`] of its own range (`cap` to `cap + 1` ticks). 2 to 9.
#[must_use]
pub fn settle_cap(cap: f64, per_tick: f64, budget: f64) -> f64 {
    let target = fold_cap(per_tick, budget);
    if !per_tick.is_finite() || per_tick <= 0.0 {
        return target;
    }
    let room = budget / per_tick;
    if room > cap - FOLD_HYSTERESIS && room < cap + 1.0 + FOLD_HYSTERESIS {
        cap.clamp(LEAST_TICKS, MOST_TICKS)
    } else {
        target
    }
}

/// The frame's `dt` with the fold capped at `cap` ticks above ×1 (unchanged at ×1 and below, and when smaller).
#[must_use]
pub fn capped_dt(dt: f32, speed: f64, cap: f64) -> f32 {
    if speed <= 1.0 || !dt.is_finite() {
        return dt;
    }
    #[allow(clippy::cast_possible_truncation)] // 2/30 to 9/30
    let most = (cap / 30.0) as f32;
    dt.min(most)
}

/// The host's time per folded tick, learned from the updates that folded 2 or more.
#[derive(Debug, Clone)]
pub struct Fold {
    mode: FoldMode,
    /// Host seconds per tick (an average that forgets: a quarter of each new update).
    per_tick: f64,
    /// The ticks the game folded into the update running (0 until its `Sg_FrameSync`).
    last_ticks: f64,
    /// The auto cap ([`settle_cap`], moved by [`Fold::learn`]).
    cap: f64,
    /// The cap last written to the log (a line only when it changes).
    logged: f64,
    /// `FFXU_SPEED_FOLD` was given: log a tally every [`TALLY_SECONDS`] (the A/B's measure).
    report: bool,
    tally: Tally,
}

/// Seconds between the A/B tally lines.
pub const TALLY_SECONDS: f64 = 5.0;

/// Updates and ticks the game ran since the last tally line, above ×1.
#[derive(Debug, Clone, Default)]
pub struct Tally {
    start: Option<Instant>,
    updates: u32,
    ticks: u32,
    most: u32,
}

impl Fold {
    #[must_use]
    pub fn new(mode: FoldMode) -> Self {
        Self {
            mode,
            per_tick: 0.0,
            last_ticks: 0.0,
            cap: MOST_TICKS,
            logged: MOST_TICKS,
            report: false,
            tally: Tally::default(),
        }
    }

    /// The game folded `ticks` into this update (its `g_VoiceHold` after `Sg_FrameSync`): kept for
    /// [`Fold::learn`] when `updateFFX` returns, and counted for the tally line when reporting.
    fn folded(&mut self, ticks: u32, now: Instant, speed: f64) {
        self.last_ticks = f64::from(ticks);
        if !self.report || speed <= 1.0 {
            self.tally = Tally::default();
            return;
        }
        let cap = self.cap();
        let t = &mut self.tally;
        let start = *t.start.get_or_insert(now);
        t.updates += 1;
        t.ticks += ticks;
        t.most = t.most.max(ticks);
        let secs = now.duration_since(start).as_secs_f64();
        if secs >= TALLY_SECONDS {
            eprintln!(
                "ffxu speed-fold: tally x{speed:.2} {:?}: {:.1} updates/s, {:.1} ticks/s, {:.2} ticks an update \
                 (most {}), cap {:.0}, {:.1} ms a tick",
                self.mode,
                f64::from(t.updates) / secs,
                f64::from(t.ticks) / secs,
                f64::from(t.ticks) / f64::from(t.updates.max(1)),
                t.most,
                cap,
                self.per_tick * 1e3
            );
            *t = Tally::default();
        }
    }

    /// One `updateFFX` took `seconds` of host time and folded `ticks`: learns from it (updates over a second are
    /// loads, not ticks; one tick is ×1 or a refused fold).
    pub fn learn(&mut self, seconds: f64, ticks: f64) {
        if !(LEAST_TICKS..=MOST_TICKS + 0.5).contains(&ticks) || !(f64::EPSILON..1.0).contains(&seconds) {
            return;
        }
        let t = seconds / ticks;
        self.per_tick = if self.per_tick > 0.0 {
            self.per_tick * 0.75 + t * 0.25
        } else {
            t
        };
        self.cap = settle_cap(self.cap, self.per_tick, FOLD_BUDGET);
    }

    /// The cap for the next update.
    #[must_use]
    pub fn cap(&self) -> f64 {
        match self.mode {
            FoldMode::Off => MOST_TICKS,
            FoldMode::Fixed(t) => t,
            FoldMode::Auto => self.cap,
        }
    }
}

static FOLD: Mutex<Option<Fold>> = Mutex::new(None);

/// Caps the frame's `dt` above ×1 so one update folds no more ticks than the host can run in [`FOLD_BUDGET`].
fn frame_sync(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let speed = e.shared().clock.speed();
    let Some(&raw) = args.stack.first() else {
        return next.call(e, args);
    };
    // `updateFFX` calls `Sg_MainLoop` (and this) once per tick of the fold; only the first call of a frame (hold
    // 0) counts the ticks, and a voice-synced cut scene counts from its own clock
    let mem = e.mem();
    if mem.read::<u32>(FS_VOICE_HOLD) != 0 || mem.read::<u32>(FS_SYNC_ON) == 1 {
        return next.call(e, args);
    }
    let dt = f32::from_bits(raw);
    let now = Instant::now();
    let cap = FOLD.lock().ok().and_then(|mut f| {
        let f = f.as_mut()?;
        let cap = f.cap();
        let used = capped_dt(dt, speed, cap);
        if (cap - f.logged).abs() >= 1.0 && speed > 1.0 {
            eprintln!(
                "ffxu speed-fold: x{speed:.2} folds at most {cap:.0} ticks an update ({:.1} ms a tick, {:?})",
                f.per_tick * 1e3,
                f.mode
            );
            f.logged = cap;
        }
        Some(used)
    });
    let r = match cap {
        Some(used) if used.to_bits() != raw => {
            let mut a = args.clone();
            a.stack[0] = used.to_bits();
            next.call(e, &a)
        }
        _ => next.call(e, args),
    };
    // the game's own count of this frame's fold: `Sg_MainLoop` runs (and takes one off) after this returns
    let ticks = e.mem().read::<u32>(FS_VOICE_HOLD).max(1);
    if let Ok(mut f) = FOLD.lock()
        && let Some(f) = f.as_mut()
    {
        f.folded(ticks, now, speed);
    }
    r
}

/// Times `updateFFX`'s own work and learns the host's cost per tick from the fold its `Sg_FrameSync` saw.
fn update_ffx(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if let Ok(mut f) = FOLD.lock()
        && let Some(f) = f.as_mut()
    {
        f.last_ticks = 0.0;
    }
    let t = Instant::now();
    let r = next.call(e, args);
    let seconds = t.elapsed().as_secs_f64();
    if e.shared().clock.speed() > 1.0
        && let Ok(mut f) = FOLD.lock()
        && let Some(f) = f.as_mut()
    {
        f.learn(seconds, f.last_ticks);
    }
    r
}

fn can_speed_up(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let mut r = next.call(e, args);
    let speed = e.shared().clock.speed();
    let keep = KEEP.load(Ordering::Relaxed);
    let original = r.eax;
    r.eax = answer(original, speed, keep);
    let seen = if original == 0 {
        let i = inputs(e);
        Some((refusal(&i), i.hash, r.eax != original))
    } else {
        None
    };
    note(seen, speed);
    r
}

/// Logs a change of the game's refusal (reason, level, overridden or not) once.
fn note(seen: Option<(Refusal, u32, bool)>, speed: f64) {
    let Ok(mut last) = LAST.lock() else { return };
    if *last == seen {
        return;
    }
    *last = seen;
    drop(last);
    match seen {
        Some((reason, hash, true)) => eprintln!(
            "ffxu speed-up: the game refuses catch-up ({}, level hash {hash} {}); x{speed:.2} folds the ticks \
             as the booster does",
            reason.name(),
            room(hash).unwrap_or("-")
        ),
        Some((reason, hash, false)) => eprintln!(
            "ffxu speed-up: the game refuses catch-up ({}, level hash {hash} {}); kept at x{speed:.2}",
            reason.name(),
            room(hash).unwrap_or("-")
        ),
        None => eprintln!("ffxu speed-up: the game allows catch-up again"),
    }
}

/// The game's own inputs, read the way `Sg_CanSpeedUp` reads them (only after a refusal).
fn inputs(e: &mut Exec) -> Inputs {
    let mut call = |addr: u32| {
        e.call(addr, Conv::Cdecl, &Args::default())
            .map_or(0, |r| r.eax)
    };
    let magic = call(MAGIC_ID);
    let hash = call(LEVEL_NAME_HASH);
    #[allow(clippy::cast_possible_truncation)] // the original's u16
    let flag = call(GET_SCENERIO_FLAG) as u16;
    let battle = call(BATTLE_CHECK);
    let video = call(VIDEO_PLAYING);
    let camera = call(MOVIE_HAVE_CAMERA);
    let uc = call(GET_UC_STATUS);
    let valefor = call(GET_INTER_VALEFOR) & 0xff;
    let busy = call(WINDOWS_BUSY);
    let mem = e.mem();
    Inputs {
        magic,
        hash,
        flag,
        battle,
        video,
        movie_camera: camera != 0 || mem.read::<u32>(WAIT_BY_TIME) != 0,
        uc,
        valefor,
        busy,
        map: mem.read(CURRENT_MAP),
        movie_fading: mem.read(MOVIE_FADING),
        blocks: SPEED_UP_BLOCKS.map(|g| mem.read(g)),
    }
}

#[cfg(test)]
mod fold_tests {
    use super::*;

    #[test]
    fn the_cap_keeps_a_heavy_update_within_the_budget() {
        // test-box, Yunalesca: `updateFFX` 87 ms for 9 ticks, 51 for 4, 25 for 2; uncapped every update folded 7-9
        assert_eq!(fold_cap(0.0097, FOLD_BUDGET), 6.0);
        assert_eq!(fold_cap(0.0125, FOLD_BUDGET), 4.0);
        // a slower host still folds 2 (×2's own), never 1
        assert_eq!(fold_cap(0.05, FOLD_BUDGET), LEAST_TICKS);
        // a light room never reaches the game's 9
        assert_eq!(fold_cap(0.002, FOLD_BUDGET), MOST_TICKS);
        // nothing learned yet: the game's cap
        assert_eq!(fold_cap(0.0, FOLD_BUDGET), MOST_TICKS);
        assert_eq!(fold_cap(f64::NAN, FOLD_BUDGET), MOST_TICKS);
    }

    #[test]
    fn dt_is_capped_only_above_x1_and_only_downwards() {
        assert!((capped_dt(0.3, 4.0, 3.0) - 0.1).abs() < 1e-6, "9 ticks due, 3 kept");
        assert_eq!(capped_dt(0.05, 4.0, 3.0), 0.05, "a fold under the cap is the game's");
        assert_eq!(capped_dt(0.3, 1.0, 3.0), 0.3, "×1 is never touched");
        assert_eq!(capped_dt(0.3, 0.5, 3.0), 0.3);
        assert_eq!(capped_dt(0.3, 4.0, MOST_TICKS), 0.3, "off / unknown: the game's own 0.3");
    }

    #[test]
    fn the_cost_is_learned_from_folding_updates_and_holds_are_ignored() {
        let mut f = Fold::new(FoldMode::Auto);
        assert_eq!(f.cap(), MOST_TICKS);
        f.learn(0.117, 9.0); // a busy box: 117 ms for 9 ticks
        assert_eq!(f.cap(), 4.0, "13 ms a tick fits 4 in 60 ms");
        f.learn(5.0, 3.0); // a pause or a load
        f.learn(0.02, 1.0); // one tick: the limiter's sleep, not work
        assert_eq!(f.cap(), 4.0);
        for _ in 0..40 {
            f.learn(0.012, 3.0); // the box frees up: 4 ms a tick
        }
        assert_eq!(f.cap(), MOST_TICKS, "back to the game's cap once the host keeps up");
    }

    #[test]
    fn the_cost_is_learned_from_the_ticks_the_game_folded() {
        let mut f = Fold::new(FoldMode::Auto);
        let t0 = Instant::now();
        f.folded(9, t0, 4.0);
        f.learn(0.117, f.last_ticks); // what update_ffx does when the update returns
        assert_eq!(f.cap(), 4.0);
        f.folded(1, t0, 4.0); // a refused fold (one tick): nothing learned
        f.learn(0.033, f.last_ticks);
        assert_eq!(f.cap(), 4.0);
    }

    #[test]
    fn a_smaller_fold_does_not_talk_the_cap_down() {
        // `updateFFX` on test-box, Yunalesca ×4: about 7 ms an update plus 9 a tick. The cap settles where the
        // update's own work fits the budget, not at 2 (the gap between updates, drawing and pacing included, did)
        let mut f = Fold::new(FoldMode::Auto);
        let mut cap = MOST_TICKS;
        for _ in 0..60 {
            f.learn(0.007 + 0.009 * cap, cap);
            cap = f.cap();
        }
        assert!(cap >= 5.0, "settled at {cap}");
    }

    #[test]
    fn a_cost_on_a_tick_boundary_does_not_flip_the_cap() {
        // test-box, save 7 at ×4 (review of B443): 6.4-6.9 ms a tick, 60 / 6.65 ≈ 9.0, and the cap flipped between 8
        // and 9 every few updates (20 log lines in 5 s). It moves only when the cost clearly crosses a tick.
        let mut f = Fold::new(FoldMode::Auto);
        let mut changes = 0;
        let mut last = f.cap();
        for i in 0..200 {
            let t = if i % 2 == 0 { 0.0069 } else { 0.0064 };
            f.learn(t * 9.0, 9.0);
            if (f.cap() - last).abs() >= 1.0 {
                changes += 1;
                last = f.cap();
            }
        }
        assert!(changes <= 1, "the cap moved {changes} times");
        // a real change still moves it, both ways
        for _ in 0..40 {
            f.learn(0.013 * 9.0, 9.0);
        }
        assert_eq!(f.cap(), 4.0);
        for _ in 0..40 {
            f.learn(0.004 * 3.0, 3.0);
        }
        assert_eq!(f.cap(), MOST_TICKS);
    }

    #[test]
    fn the_mode_comes_from_the_environment() {
        assert_eq!(FoldMode::parse(None), FoldMode::Auto);
        assert_eq!(FoldMode::parse(Some("auto")), FoldMode::Auto);
        assert_eq!(FoldMode::parse(Some("off")), FoldMode::Off);
        assert_eq!(FoldMode::parse(Some("3")), FoldMode::Fixed(3.0));
        assert_eq!(FoldMode::parse(Some("1")), FoldMode::Fixed(LEAST_TICKS));
        assert_eq!(FoldMode::parse(Some("40")), FoldMode::Fixed(MOST_TICKS));
        assert_eq!(Fold::new(FoldMode::Off).cap(), MOST_TICKS);
        assert_eq!(Fold::new(FoldMode::Fixed(4.0)).cap(), 4.0);
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_bridge::{Host, VecMem};

    /// The game's memory and callees for `ffx_sg`'s port of `Sg_CanSpeedUp`.
    struct Fake {
        mem: VecMem,
        i: Inputs,
        booster: u32,
    }

    impl Mem for Fake {
        fn read_bytes(&self, addr: u32, out: &mut [u8]) {
            self.mem.read_bytes(addr, out);
        }
        fn write_bytes(&mut self, addr: u32, data: &[u8]) {
            self.mem.write_bytes(addr, data);
        }
        fn image_base(&self) -> u32 {
            self.mem.image_base()
        }
    }

    impl Host for Fake {
        fn call(&mut self, addr: u32, _args: &[u32]) -> u32 {
            let i = &self.i;
            match addr {
                MAGIC_ID => i.magic,
                LEVEL_NAME_HASH => i.hash,
                GET_SCENERIO_FLAG => u32::from(i.flag),
                BATTLE_CHECK => i.battle,
                VIDEO_PLAYING => i.video,
                MOVIE_HAVE_CAMERA => u32::from(i.movie_camera),
                GET_UC_STATUS => i.uc,
                GET_INTER_VALEFOR => i.valefor,
                WINDOWS_BUSY => i.busy,
                ffx_sg::state::bridge::IS_SPEEDING_UP => self.booster,
                _ => panic!("unexpected call {addr:#x}"),
            }
        }
    }

    /// The original's answer for `i` (booster on or off).
    fn game(i: Inputs, booster: u32) -> u32 {
        let mut mem = VecMem::new(0x0110_0000, 0x0030_0000);
        mem.write(CURRENT_MAP, i.map);
        mem.write(MOVIE_FADING, i.movie_fading);
        for (g, v) in SPEED_UP_BLOCKS.iter().zip(i.blocks) {
            mem.write(*g, v);
        }
        let mut f = Fake { mem, i, booster };
        ffx_sg::state::bridge::can_speed_up(&mut f)
    }

    fn rng(seed: &mut u64) -> u32 {
        *seed ^= *seed << 13;
        *seed ^= *seed >> 7;
        *seed ^= *seed << 17;
        (*seed >> 16) as u32
    }

    /// A value drawn from the ones the original compares with, or another.
    fn pick(seed: &mut u64, of: &[u32]) -> u32 {
        let k = rng(seed) as usize % (of.len() + 1);
        of.get(k).copied().unwrap_or_else(|| rng(seed) & 0xffff)
    }

    fn random(seed: &mut u64) -> Inputs {
        let hashes: Vec<u32> = CONTROL_LEVELS
            .iter()
            .map(|&(h, _)| h)
            .chain(STORY_LEVELS.iter().map(|&(h, _)| h))
            .chain([0x01f8])
            .collect();
        Inputs {
            magic: if rng(seed).is_multiple_of(3) {
                pick(seed, &[0x14a, 0x14c, 0x17d, 0x132, 0xa9, 0x1b5, 0x1b6, 0xcd])
            } else {
                u32::MAX
            },
            hash: pick(seed, &hashes),
            flag: pick(seed, &[0x5be, 0x2de, 0x309, 0xc3f, 0xb68]) as u16,
            battle: pick(seed, &[0, 0, 1]).min(1),
            video: u32::from(rng(seed).is_multiple_of(8)),
            movie_camera: rng(seed) & 1 != 0,
            uc: pick(seed, &[0, 1, 2]).min(2),
            valefor: pick(seed, &[0, 4, 0x84, 0x80]) & 0xff,
            busy: pick(seed, &[0, 1, 2]).min(2),
            map: pick(seed, &[0xd0, 0xa4, 0x5f, 0x78, 0x7f, 0x3b, 203]),
            movie_fading: u32::from(rng(seed).is_multiple_of(16)),
            blocks: [0, 1, 2].map(|_| u32::from(rng(seed).is_multiple_of(24))),
        }
    }

    #[test]
    fn the_refusal_census_matches_the_original_on_every_input() {
        let mut seed = 0x9e37_79b9_7f4a_7c15;
        let (mut refused, mut allowed) = (0, 0);
        for _ in 0..50_000 {
            let i = random(&mut seed);
            let original = game(i, 0);
            let r = refusal(&i);
            assert_eq!(original == 0, r != Refusal::None, "{i:x?}: game {original}, ours {r:?}");
            if original == 0 { refused += 1 } else { allowed += 1 }
            // the booster skips every refusal
            assert_eq!(game(i, 1), 1, "{i:x?}");
        }
        assert!(refused > 10_000 && allowed > 10_000, "{refused} refused, {allowed} allowed");
    }

    /// The owner's room: inside Sin (`sins02`, map 203), walking, at x2.
    fn sins02_walking() -> Inputs {
        Inputs { hash: 0x1f7, uc: 1, map: 203, magic: u32::MAX, ..Inputs::default() }
    }

    #[test]
    fn sins02_refuses_while_the_player_walks() {
        let i = sins02_walking();
        assert_eq!(game(i, 0), 0);
        assert_eq!(refusal(&i), Refusal::Control);
        // without control (a cutscene) it allows
        assert_eq!(game(Inputs { uc: 0, ..i }, 0), 1);
    }

    #[test]
    fn above_x1_every_refusal_folds_like_the_booster() {
        let mut seed = 0x1234_5678_9abc_def1;
        for _ in 0..20_000 {
            let i = random(&mut seed);
            let original = game(i, 0);
            for speed in [1.5, 2.0, 4.0, 16.0] {
                assert_eq!(answer(original, speed, false), game(i, 1), "{i:x?} at x{speed}");
            }
        }
        assert_eq!(answer(game(sins02_walking(), 0), 2.0, false), 1);
    }

    #[test]
    fn at_x1_and_below_the_game_answers() {
        for original in [0, 1] {
            for speed in [0.25, 0.5, 1.0] {
                assert_eq!(answer(original, speed, false), original);
            }
            // the A/B switch keeps the game's at every speed
            assert_eq!(answer(original, 4.0, true), original);
        }
    }

    /// `hashU` (`ffx_vfx::small::hash_u`, ported from the game): the level hash is `hashU("/map/AREA/ROOM/")`.
    fn hash_u(s: &str) -> u32 {
        let (mut h, mut a) = (0i32, 0x7ab7i32);
        for c in s.bytes() {
            h = h.wrapping_mul(a).wrapping_add(i32::from(c.cast_signed())).wrapping_rem(10007);
            a = a.wrapping_mul(0x6af5).wrapping_rem(10006);
        }
        (if h < 0 { h + 10007 } else { h }).cast_unsigned()
    }

    fn level(room: &str) -> u32 {
        hash_u(&format!("/map/{}/{room}/", &room[..4]))
    }

    #[test]
    fn every_refusing_level_is_named_by_its_hash() {
        for &(hash, room) in CONTROL_LEVELS.iter().chain(&STORY_LEVELS) {
            assert_eq!(level(room), hash, "{room}");
            assert_eq!(super::room(hash), Some(room));
        }
        // every level hash the original compares with (the census's) is one of them
        for hash in [0x1cd6, 0x56d, 0x24f9, 0x1b4f, 0x7b4, 0x1c99, 0x1ca, 0x6e1] {
            assert!(STORY_LEVELS.iter().any(|&(h, _)| h == hash), "{hash:#x}");
        }
        // the two the lane left unnamed
        assert_eq!(room(6991), Some("sins07"));
        assert_eq!(room(1761), Some("slik02"));
        assert_eq!(room(0x01f8), None);
    }

    #[test]
    fn every_control_level_is_a_logged_room() {
        let mut rooms: Vec<&str> = CONTROL_LEVELS.iter().map(|&(_, r)| r).collect();
        rooms.sort_unstable();
        rooms.dedup();
        assert_eq!(rooms.len(), 8);
        for &(hash, room) in &CONTROL_LEVELS {
            let i = Inputs { hash, uc: 1, map: 1, ..Inputs::default() };
            assert_eq!(game(i, 0), 0, "{room}");
            assert_eq!(answer(game(i, 0), 2.0, false), 1, "{room}");
        }
    }
}
