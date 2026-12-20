// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B579, sin-forced-paths): the C ABI of a room's forced-direction event lines.
//
// Header block: native/include/ffx_unity_map.h.

//! What the map reads about the places where a room's event script forces the player's direction.
use super::with_game;
use crate::forced_paths::Verdict;
use crate::game::Game;

/// One event line trigger whose script forces the player's direction. Matches `ffxu_forced_line` in
/// `native/include/ffx_unity_map.h`.
#[repr(C)]
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct FfxuForcedLine {
    /// The worker's index in the room's event script.
    pub worker: u32,
    /// 1: to the higher floor only (a climb); 2: to the lower floor only (a drop).
    pub direction: i32,
    /// Where the script's first carry takes the player: x and z, in thousandths of a field unit, from the line's
    /// middle; 0, 0 when the script computes it.
    pub to_x: i32,
    pub to_z: i32,
}

impl From<Verdict> for i32 {
    fn from(verdict: Verdict) -> Self {
        match verdict {
            Verdict::Up => 1,
            Verdict::Down => 2,
            Verdict::Undecided => 0,
        }
    }
}

/// A field length in thousandths of a field unit, as the row's int says it.
fn thousandths(v: f32) -> i32 {
    (v * 1000.0).round().clamp(i32::MIN as f32, i32::MAX as f32) as i32
}

/// Lane B579 (sin-forced-paths): copies up to `cap` forced lines of room `map` into `out`, read from the room's
/// event script in the classic archive (on a thread the first time the map is asked for). Returns the room's
/// count (0 or more: only the lines the reader decides) once its script was read, -1 before the game runs or
/// without the archive, -2 while the room's script is still being read (ask again).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_forced_lines(
    g: *mut Game,
    map: u16,
    out: *mut FfxuForcedLine,
    cap: u32,
) -> i32 {
    if g.is_null() {
        return -1;
    }
    unsafe {
        with_game(g, |g| {
            let Some(_shared) = g.shared().filter(|_| g.running()) else {
                return -1;
            };
            let Some(read) = crate::forced_paths::room(map) else {
                return -2;
            };
            if !read.available {
                return -1;
            }
            let lines = &read.lines;
            for (i, line) in lines.iter().enumerate() {
                if !out.is_null() && u32::try_from(i).is_ok_and(|n| n < cap) {
                    // SAFETY: caller passes `out` writable for `cap` rows; `i < cap` here.
                    *out.add(i) = FfxuForcedLine {
                        worker: u32::try_from(line.worker).unwrap_or(u32::MAX),
                        direction: i32::from(line.verdict),
                        to_x: thousandths(line.to[0]),
                        to_z: thousandths(line.to[1]),
                    };
                }
            }
            i32::try_from(lines.len()).unwrap_or(i32::MAX)
        })
    }
}
