// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B39, first-person-turn): the leader turned to a heading the camera asks for.

//! The player character turned, standing, to a heading FFXU's first-person camera asks for.
//!
//! The game turns a character by two fields: the direction `+0x168` (`Ch_SetDir`) and the facing `+0x158`.
//! Every update `Ch_MoveMotion` (and `Ch_AutoMotion` for motion type 2) turns the facing towards the direction
//! at the game's own rate (`Angle_Approach`, its standing step while the speed is 0). `Sg_ControlPlayer` writes
//! the direction only while the stick or the d-pad gives one: standing, it sets the speed to 0 and leaves the
//! direction as the last walk left it. So a heading is handed to the game by writing the player's direction only,
//! at the frame boundary, and only while the game itself would leave it alone:
//!
//! - a heading was asked for within [`FRESH`] (FFXU asks every frame while First person is drawn);
//! - the game has a player (`Sg_SetPlayer`) and gives the player the control (`Sg_GetPlayerControlEnable`'s
//!   global);
//! - the player stands (speed 0) and the four direction levels of `Sg_ControlPlayer` are all 0 (no stick or
//!   d-pad turn under way), and no fixed direction is set (`Sg_PlayerSetDirFix`).
//!
//! The game's own walk then overwrites the direction from the (turned) stick, as always. Nothing is written in
//! the game's camera mode, so the developer-save sweep is unchanged.
use std::sync::Mutex;
use std::sync::PoisonError;
use std::sync::atomic::{AtomicU32, Ordering};
use std::time::{Duration, Instant};

use ffx_bridge::{Global, Mem};

/// `Sg_SetPlayer`'s player character (0: none).
pub const PLAYER: Global<u32> = Global::new(0x0130_0788);
/// `Sg_GetPlayerControlEnable`'s global (`u32`, non-zero: the player has the control).
pub const CONTROL_ENABLE: Global<u32> = Global::new(0x00c4_96d8);
/// `Sg_ControlPlayer`'s four direction levels (up, down, right, left; 0..=256).
pub const LEVELS: [Global<i32>; 4] = [
    Global::new(0x0130_078c),
    Global::new(0x0130_0790),
    Global::new(0x0130_0794),
    Global::new(0x0130_0798),
];
/// `Sg_PlayerSetDirFix`'s flag.
pub const DIR_FIX_ON: Global<u8> = Global::new(0x0130_07c4);
/// A character's speed, facing and direction (`f32`; ffx-chara's layout).
pub const SP: u32 = 0x154;
pub const ROT: u32 = 0x158;
pub const DIR: u32 = 0x168;

/// How long an asked heading holds without being asked again (FFXU asks every frame; a stalled frame loop or a
/// mode left without a clear must not keep turning the player).
pub const FRESH: Duration = Duration::from_millis(500);

/// Why the last boundary wrote nothing (or 0: it wrote).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
#[repr(u32)]
pub enum Skip {
    Wrote = 0,
    NotAsked = 1,
    NoPlayer = 2,
    NoControl = 3,
    Moving = 4,
    Steering = 5,
    DirFixed = 6,
    Already = 7,
}

/// The angle in (-pi, pi].
#[must_use]
pub fn wrap(a: f32) -> f32 {
    use std::f32::consts::{PI, TAU};
    if !a.is_finite() {
        return 0.0;
    }
    let mut r = a.rem_euclid(TAU);
    if r > PI {
        r -= TAU;
    }
    r
}

/// One boundary: writes `wanted` (radians, the game's direction) as the player's direction when it may.
pub fn apply(mem: &mut impl Mem, wanted: Option<f32>) -> Skip {
    let Some(wanted) = wanted.filter(|w| w.is_finite()) else {
        return Skip::NotAsked;
    };
    let player = PLAYER.get(mem);
    if player == 0 {
        return Skip::NoPlayer;
    }
    if CONTROL_ENABLE.get(mem) == 0 {
        return Skip::NoControl;
    }
    if mem.read::<f32>(player + SP) != 0.0 {
        return Skip::Moving;
    }
    if LEVELS.iter().any(|l| l.get(mem) != 0) {
        return Skip::Steering;
    }
    if DIR_FIX_ON.get(mem) != 0 {
        return Skip::DirFixed;
    }
    let w = wrap(wanted);
    if mem.read::<f32>(player + DIR) == w {
        return Skip::Already;
    }
    mem.write(player + DIR, w);
    Skip::Wrote
}

struct Asked {
    heading: f32,
    at: Instant,
}

static ASKED: Mutex<Option<Asked>> = Mutex::new(None);
static WRITES: AtomicU32 = AtomicU32::new(0);
static LAST_SKIP: AtomicU32 = AtomicU32::new(Skip::NotAsked as u32);
static LAST_ROT: AtomicU32 = AtomicU32::new(0);
static LAST_DIR: AtomicU32 = AtomicU32::new(0);

/// FFXU asks for `heading` (radians, the game's direction), or for none.
pub fn ask(heading: Option<f32>) {
    let mut a = ASKED.lock().unwrap_or_else(PoisonError::into_inner);
    *a = heading.filter(|h| h.is_finite()).map(|heading| Asked {
        heading,
        at: Instant::now(),
    });
}

fn wanted_now() -> Option<f32> {
    let a = ASKED.lock().unwrap_or_else(PoisonError::into_inner);
    a.as_ref()
        .filter(|a| a.at.elapsed() <= FRESH)
        .map(|a| a.heading)
}

/// The writes so far, the last boundary's [`Skip`], and the player's facing and direction then (`f32` bits).
#[must_use]
pub fn state() -> [u32; 4] {
    [
        WRITES.load(Ordering::Relaxed),
        LAST_SKIP.load(Ordering::Relaxed),
        LAST_ROT.load(Ordering::Relaxed),
        LAST_DIR.load(Ordering::Relaxed),
    ]
}

/// The game thread's boundary (`crate::game::run_frame_jobs`).
pub fn observe(exec: &mut ffx_host::exec::Exec) {
    let wanted = wanted_now();
    if wanted.is_none() && LAST_SKIP.load(Ordering::Relaxed) == Skip::NotAsked as u32 {
        return;
    }
    let mut mem = exec.mem();
    let skip = apply(&mut mem, wanted);
    if skip == Skip::Wrote {
        WRITES.fetch_add(1, Ordering::Relaxed);
    }
    LAST_SKIP.store(skip as u32, Ordering::Relaxed);
    let player = PLAYER.get(&mem);
    if player != 0 {
        LAST_ROT.store(mem.read::<f32>(player + ROT).to_bits(), Ordering::Relaxed);
        LAST_DIR.store(mem.read::<f32>(player + DIR).to_bits(), Ordering::Relaxed);
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_bridge::VecMem;

    const CHR: u32 = 0x0200_0000;

    fn mem() -> VecMem {
        // one buffer from the control flag's page up past the player's record
        let mut m = VecMem::new(0x00c4_0000, (CHR + 0x1000 - 0x00c4_0000) as usize);
        PLAYER.set(&mut m, CHR);
        CONTROL_ENABLE.set(&mut m, 1);
        m.write(CHR + DIR, 0.25f32);
        m
    }

    #[test]
    fn writes_the_direction_while_standing_with_the_control() {
        let mut m = mem();
        assert_eq!(apply(&mut m, Some(1.5)), Skip::Wrote);
        assert_eq!(m.read::<f32>(CHR + DIR), 1.5);
        // the facing is the game's own to turn
        assert_eq!(m.read::<f32>(CHR + ROT), 0.0);
        assert_eq!(apply(&mut m, Some(1.5)), Skip::Already);
    }

    #[test]
    fn wraps_the_heading() {
        let mut m = mem();
        apply(&mut m, Some(std::f32::consts::PI * 3.0 - 0.5));
        assert!((m.read::<f32>(CHR + DIR) - (std::f32::consts::PI - 0.5)).abs() < 1e-5);
        assert!((wrap(-4.0) - (std::f32::consts::TAU - 4.0)).abs() < 1e-5);
        assert_eq!(wrap(f32::NAN), 0.0);
    }

    #[test]
    fn leaves_the_game_alone_otherwise() {
        fn set(m: &mut VecMem, why: Skip) {
            match why {
                Skip::NoPlayer => PLAYER.set(m, 0),
                Skip::NoControl => CONTROL_ENABLE.set(m, 0),
                Skip::Moving => m.write(CHR + SP, 12.0f32),
                Skip::Steering => LEVELS[2].set(m, 32),
                _ => DIR_FIX_ON.set(m, 1),
            }
        }
        for why in [
            Skip::NoPlayer,
            Skip::NoControl,
            Skip::Moving,
            Skip::Steering,
            Skip::DirFixed,
        ] {
            let mut m = mem();
            set(&mut m, why);
            assert_eq!(apply(&mut m, Some(1.5)), why);
            assert_eq!(m.read::<f32>(CHR + DIR), 0.25, "{why:?} wrote");
        }
        let mut m = mem();
        assert_eq!(apply(&mut m, None), Skip::NotAsked);
        assert_eq!(apply(&mut m, Some(f32::NAN)), Skip::NotAsked);
        assert_eq!(m.read::<f32>(CHR + DIR), 0.25);
    }
}
