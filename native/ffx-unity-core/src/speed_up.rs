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

use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, Ordering};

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
