// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B134, enemy-editor): C ABI for the Enemies and Formations editor.
//
// Header block: native/include/ffx_unity_enemy_editor.h.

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

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_editor_monsters_list(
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
        crate::enemy_editor::list_monsters(Path::new(game), Path::new(mods), lang)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_editor_monster_get(
    game_dir: *const c_char,
    mods_dir: *const c_char,
    language: *const c_char,
    monster_id: u32,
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
        let id = u16::try_from(monster_id).map_err(|_| "monster id out of range".to_owned())?;
        crate::enemy_editor::get_monster(Path::new(game), Path::new(mods), lang, id)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_editor_monster_save(
    game_dir: *const c_char,
    mods_dir: *const c_char,
    language: *const c_char,
    monster_id: u32,
    changes_json: *const c_char,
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
        let id = u16::try_from(monster_id).map_err(|_| "monster id out of range".to_owned())?;
        let text = unsafe { string(changes_json) }.map_err(str::to_owned)?;
        let changes: serde_json::Value =
            serde_json::from_str(text).map_err(|e| format!("changes json: {e}"))?;
        crate::enemy_editor::save_monster(Path::new(game), Path::new(mods), lang, id, &changes)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_editor_monster_revert(
    game_dir: *const c_char,
    mods_dir: *const c_char,
    language: *const c_char,
    monster_id: u32,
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
        let id = u16::try_from(monster_id).map_err(|_| "monster id out of range".to_owned())?;
        crate::enemy_editor::revert_monster(Path::new(game), Path::new(mods), lang, id)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_editor_mod_revert_all(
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
        crate::enemy_editor::revert_all_mod(Path::new(game), Path::new(mods), lang)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_editor_fields_list(
    game_dir: *const c_char,
    mods_dir: *const c_char,
    language: *const c_char,
    current_map: i32,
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
        crate::enemy_editor::list_fields(Path::new(game), Path::new(mods), lang, current_map)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_editor_field_get(
    game_dir: *const c_char,
    mods_dir: *const c_char,
    language: *const c_char,
    field_index: u32,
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
        crate::enemy_editor::get_field(
            Path::new(game),
            Path::new(mods),
            lang,
            field_index as usize,
        )
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_editor_group_save(
    game_dir: *const c_char,
    mods_dir: *const c_char,
    language: *const c_char,
    args_json: *const c_char,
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
        let text = unsafe { string(args_json) }.map_err(str::to_owned)?;
        let args: serde_json::Value =
            serde_json::from_str(text).map_err(|e| format!("args json: {e}"))?;
        crate::enemy_editor::save_group(Path::new(game), Path::new(mods), lang, &args)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_editor_formation_save(
    game_dir: *const c_char,
    mods_dir: *const c_char,
    language: *const c_char,
    args_json: *const c_char,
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
        let text = unsafe { string(args_json) }.map_err(str::to_owned)?;
        let args: serde_json::Value =
            serde_json::from_str(text).map_err(|e| format!("args json: {e}"))?;
        crate::enemy_editor::save_formation(Path::new(game), Path::new(mods), lang, &args)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_editor_formation_revert(
    game_dir: *const c_char,
    mods_dir: *const c_char,
    language: *const c_char,
    name: *const c_char,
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
        let file = unsafe { string(name) }.map_err(str::to_owned)?;
        crate::enemy_editor::revert_formation(Path::new(game), Path::new(mods), lang, file)
    })
}
