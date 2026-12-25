// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B614, mp-encounters): the C ABI of `crate::encounter_gate`.
//
// Header block: native/include/ffx_unity_core.h.

//! Random battles as a mod may steer them, a room's formations, whether a battle's label exists, and a mod's room jump.
use std::ffi::c_char;

use serde_json::json;

use super::classic::boundary;
use super::{with_game, write_error, write_json, write_text};
use crate::classic::classic;
use crate::encounter_gate::{self, Status};
use crate::game::Game;

/// What the frontend wants of the random battles from now on (`flags`: 1 none, 2 hold those that come, 0 the game's own
/// way); it holds for 10 s after it was last said. Always 1: taking a wish back needs no game.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_encounters_want(_: *mut Game, flags: u32) -> i32 {
    encounter_gate::want(flags);
    1
}

/// Whether a step can lead to a random battle, and who says no. 1 when written, 0 without a running game or for a
/// null `out`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_encounters_status(g: *mut Game, out: *mut Status) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared() else { return 0 };
            out.write(encounter_gate::status(shared.arena()));
            1
        })
    }
}

/// Room `room`'s random battles as the game's own tables have them now, as JSON: `{"ready":false}` before they are read
/// or without the archive, else `ready`, `map` (0: the room has none) and `groups`: each `map`, `rate`, `level` and
/// `formations` (`id`, `weight`).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_encounter_zone(g: *mut Game, room: i32, buf: *mut c_char, cap: u32) -> i32 {
    let shared = unsafe { with_game(g, |g| g.shared()) };
    boundary(-1, || {
        let entrances = u16::try_from(room).ok().and_then(|r| classic().room_entrances(r));
        let value = match (shared, entrances) {
            (Some(s), Some(entrances)) if crate::encounters::ready(s.arena()) => {
                let (map, groups) = crate::encounters::zone_of(s.arena(), &entrances).unwrap_or_default();
                let groups: Vec<_> = groups
                    .iter()
                    .map(|g| {
                        let formations: Vec<_> =
                            g.formations.iter().map(|(id, weight)| json!({"id": id, "weight": weight})).collect();
                        let level = crate::encounters::level_of(&g.file).unwrap_or_default();
                        json!({"map": g.map, "rate": g.rate, "level": level, "formations": formations})
                    })
                    .collect();
                json!({"ready": true, "map": map, "groups": groups})
            }
            _ => json!({"ready": false}),
        };
        unsafe { write_json(buf, cap, &value) }
    })
}

/// Whether the game's own tables have the battle `label` (`map << 16 | formation`), which may be another player's word:
/// 1 yes, 0 no, -1 when nobody can tell (no running game, or its tables are not read yet).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_label_exists(g: *mut Game, label: u32) -> i32 {
    let shared = unsafe { with_game(g, |g| g.shared()) };
    boundary(-1, || shared.and_then(|s| crate::encounters::has_label(s.arena(), label)).map_or(-1, i32::from))
}

/// Takes the player to (`room`, `entrance`) at the next frame boundary, for a mod: 0 (empty text) when asked for, else
/// the UTF-8 length of the reason why not, -1 on an error.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_field_warp(
    g: *mut Game,
    room: i32,
    entrance: i32,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    if g.is_null() {
        return unsafe { write_error(buf, cap, "no game handle") };
    }
    unsafe { warp_answer(g, buf, cap, |g| g.field_warp(room, entrance)) }
}

/// [`ffxu_field_warp`]'s answer to what `ask` says.
unsafe fn warp_answer(
    g: *mut Game,
    buf: *mut c_char,
    cap: u32,
    ask: impl FnOnce(&mut Game) -> Result<(), String>,
) -> i32 {
    // a panic is with_game's default: None, never the 0 of a warp that was asked for
    match unsafe { with_game(g, |g| Some(ask(g).err().unwrap_or_default())) } {
        Some(why) => unsafe { write_text(buf, cap, &why) },
        None => unsafe { write_error(buf, cap, "panic in native plugin") },
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::CStr;

    #[test]
    fn a_panic_in_a_warp_is_an_error_and_never_asked_for() {
        let mut g = crate::game::tests::unstarted_game();
        let mut answer = |ask: fn(&mut Game) -> Result<(), String>| {
            let mut buf = [0 as c_char; 64];
            let n = unsafe { warp_answer(&raw mut g, buf.as_mut_ptr(), 64, ask) };
            (n, unsafe { CStr::from_ptr(buf.as_ptr()) }.to_str().unwrap().to_owned())
        };
        assert_eq!(answer(|_| Ok(())), (0, String::new()));
        assert_eq!(answer(|_| Err("no".into())), (2, "no".into()));
        assert_eq!(answer(|_| panic!("planted")), (-1, "panic in native plugin".into()));
    }

    /// The comments of this lane's header block send a reader only to calls that a header declares.
    #[test]
    fn the_header_names_only_calls_that_exist() {
        let dir = std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("../include");
        let (mut declared, mut core) = (std::collections::HashSet::new(), String::new());
        for file in std::fs::read_dir(dir).unwrap() {
            let path = file.unwrap().path();
            let text = std::fs::read_to_string(&path).unwrap();
            let code: String = text.split("/*").map(|part| part.split_once("*/").map_or(part, |p| p.1)).collect();
            declared.extend(calls(&code));
            if path.ends_with("ffx_unity_core.h") {
                core = text;
            }
        }
        let from = core.find("/* Lane B614 (mp-encounters)").expect("the lane's block");
        let to = from + core[from..].find("int32_t ffxu_field_warp(").expect("its last call");
        let named = calls(&core[from..to]);
        assert!(named.contains("ffxu_encounters_want") && declared.contains("ffxu_encounters_want"));
        assert_eq!(named.difference(&declared).collect::<Vec<_>>(), [""; 0]);
    }

    fn calls(text: &str) -> std::collections::HashSet<String> {
        text.split(|c: char| !(c.is_ascii_alphanumeric() || c == '_'))
            .filter(|w| w.starts_with("ffxu_"))
            .map(str::to_owned)
            .collect()
    }
}
