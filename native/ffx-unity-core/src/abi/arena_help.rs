// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B506, arena-helper): C ABI for the Monster Arena keeper screens'
// area names.
//
// Header block: native/include/ffx_unity_enemy_editor.h (the editor family).

use std::ffi::c_char;
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::path::Path;

use super::{string, write_error, write_json};

fn run_json(
    buf: *mut c_char,
    cap: u32,
    f: impl FnOnce() -> Result<serde_json::Value, String>,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| match f() {
        Ok(v) => unsafe { write_json(buf, cap, &v) },
        Err(e) => unsafe { write_error(buf, cap, &e) },
    }))
    .unwrap_or(-1)
}

/// `{"title", "labels": [{"text_idx", "name", "rosters"}...], "areas": [{"area",
/// "name"}...]}`: the labels in keeper order, and (lane B537) the game's own name of every Area
/// Conquest area no keeper page lists; see `crate::arena_names::arena_help`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_editor_arena_help(
    game_dir: *const c_char,
    mods_dir: *const c_char,
    language: *const c_char,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    run_json(buf, cap, || {
        let game = unsafe { string(game_dir) }.map_err(str::to_owned)?;
        let mods = unsafe { string(mods_dir) }.map_err(str::to_owned)?;
        let lang = if language.is_null() {
            "en"
        } else {
            unsafe { string(language) }.unwrap_or("en")
        };
        crate::arena_names::arena_help(Path::new(&game), Path::new(&mods), lang)
    })
}
