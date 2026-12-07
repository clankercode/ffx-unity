// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B138, kernel-text-editor): one C entry for the editors on the shared backend: a JSON
// request `{"op": "...", ...}` in, a JSON answer out, so a new editor (the story and plot editor
// next) adds ops, not exports.
//
// Header block: native/include/ffx_unity_editors.h.

use std::ffi::c_char;
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::path::Path;

use serde_json::{Value, json};

use super::{string, write_error, write_json};
use crate::{editor_mod, kernel_editor, text_editor};

fn str_arg<'a>(req: &'a Value, key: &str) -> Result<&'a str, String> {
    req[key].as_str().ok_or_else(|| format!("request needs a string `{key}`"))
}

fn u64_arg(req: &Value, key: &str) -> Result<u64, String> {
    req[key].as_u64().ok_or_else(|| format!("request needs a whole number `{key}`"))
}

/// Runs one editor request. `mods` is the folder that holds `ffxu-editor/` (may be empty for the
/// read-only Lua ops: then the archive's data).
pub(crate) fn dispatch(game: &Path, mods: &Path, lang: &str, req: &Value) -> Result<Value, String> {
    let op = str_arg(req, "op")?;
    match op {
        "kernel.tables" => kernel_editor::tables(game, mods, lang),
        "kernel.rows" => kernel_editor::rows(game, mods, lang, str_arg(req, "table")?),
        "kernel.record" => kernel_editor::record(game, mods, lang, str_arg(req, "table")?, u64_arg(req, "id")?),
        "kernel.save" => kernel_editor::save(game, mods, lang, str_arg(req, "table")?, u64_arg(req, "id")?, &req["changes"]),
        "kernel.revert" => kernel_editor::revert(game, mods, lang, str_arg(req, "table")?, u64_arg(req, "id")?),
        "kernel.revert_table" => kernel_editor::revert_table(game, mods, lang, str_arg(req, "table")?),
        "kernel.values" => {
            let g = editor_mod::game(game)?;
            let mods = (!mods.as_os_str().is_empty()).then_some(mods);
            kernel_editor::values(&g, mods, lang, str_arg(req, "table")?, u64_arg(req, "id")?)
        }
        "text.documents" => text_editor::documents(game, mods, lang),
        "text.document" => text_editor::document(game, mods, lang, str_arg(req, "id")?),
        "text.search" => {
            let limit = req["limit"].as_u64().unwrap_or(200).min(2000);
            text_editor::search(game, mods, lang, str_arg(req, "query")?, usize::try_from(limit).unwrap_or(200))
        }
        "text.save" => text_editor::save(game, mods, lang, str_arg(req, "id")?, &req["changes"]),
        "text.revert" => text_editor::revert(game, mods, lang, str_arg(req, "id")?, req["key"].as_str().unwrap_or("")),
        "text.line" => {
            let g = editor_mod::game(game)?;
            let mods = (!mods.as_os_str().is_empty()).then_some(mods);
            let text = text_editor::line(&g, mods, lang, str_arg(req, "id")?, str_arg(req, "key")?)?;
            Ok(json!({"text": text}))
        }
        "mod.files" => Ok(json!({"mod_id": editor_mod::EDITOR_MOD_ID, "files": editor_mod::mod_files(mods)})),
        "mod.revert_all" => {
            let g = editor_mod::game(game)?;
            Ok(json!({"removed_files": editor_mod::revert_all(&g, mods)?}))
        }
        other => Err(format!("unknown editor op {other}")),
    }
}

/// One editor request (`request_json`: `{"op": …}`); the answer's JSON in `buf`. Returns the
/// answer's length (call again with a larger `buf` when it is `cap` or more), or -1 with the
/// error text in `buf`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_editor_call(
    game_dir: *const c_char,
    mods_dir: *const c_char,
    language: *const c_char,
    request_json: *const c_char,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let run = || -> Result<Value, String> {
            let game = unsafe { string(game_dir) }.map_err(str::to_owned)?;
            let mods = if mods_dir.is_null() { "" } else { unsafe { string(mods_dir) }.map_err(str::to_owned)? };
            let lang = if language.is_null() { "en" } else { unsafe { string(language) }.unwrap_or("en") };
            let text = unsafe { string(request_json) }.map_err(str::to_owned)?;
            let req: Value = serde_json::from_str(text).map_err(|e| format!("request json: {e}"))?;
            dispatch(Path::new(game), Path::new(mods), lang, &req)
        };
        match run() {
            Ok(v) => unsafe { write_json(buf, cap, &v) },
            Err(e) => unsafe { write_error(buf, cap, &e) },
        }
    }))
    .unwrap_or(-1)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn unknown_ops_and_missing_arguments_answer_errors() {
        let p = Path::new("/nonexistent");
        assert!(dispatch(p, p, "en", &json!({"op": "nope"})).unwrap_err().contains("unknown editor op"));
        assert!(dispatch(p, p, "en", &json!({})).unwrap_err().contains("`op`"));
        assert!(dispatch(p, p, "en", &json!({"op": "kernel.rows"})).unwrap_err().contains("`table`"));
    }

    #[test]
    fn the_c_entry_reports_bad_json_as_an_error() {
        let mut buf = vec![0 as c_char; 256];
        let game = c"/nonexistent";
        let req = c"{not json";
        let n = unsafe { ffxu_editor_call(game.as_ptr(), std::ptr::null(), std::ptr::null(), req.as_ptr(), buf.as_mut_ptr(), 256) };
        assert_eq!(n, -1);
        let msg = unsafe { std::ffi::CStr::from_ptr(buf.as_ptr()) }.to_string_lossy().into_owned();
        assert!(msg.contains("request json"), "{msg}");
    }

    /// Every mutating op through `ffxu_editor_call` refuses escapes in table/document names, empty
    /// mods_dir, a mods_dir inside the game folder, and symlinked editor-mod folders. Needs the game.
    #[test]
    fn editor_call_refuses_path_escapes_and_null_mods_dir() {
        let Some(game_dir) = crate::test_support::game_dir("abi::editors::editor_call_refuses_path_escapes_and_null_mods_dir") else {
            return;
        };
        let root = std::env::temp_dir().join(format!("ffxu-abi-editors-escape-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&root);
        let mods = root.join("mods");
        std::fs::create_dir_all(&mods).unwrap();

        // Empty mods_dir refused on mutating ops (never writes ./ffxu-editor in CWD)
        for req in [
            json!({"op": "kernel.save", "table": "item", "id": 0, "changes": {"power": 10}}),
            json!({"op": "kernel.revert", "table": "item", "id": 0}),
            json!({"op": "kernel.revert_table", "table": "item"}),
            json!({"op": "text.save", "id": "scene:bsil0000", "changes": [{"key": "0", "text": "hi"}]}),
            json!({"op": "text.revert", "id": "scene:bsil0000", "key": ""}),
            json!({"op": "mod.revert_all"}),
        ] {
            assert!(dispatch(&game_dir, Path::new(""), "en", &req).is_err(), "empty mods_dir must fail: {req}");
        }

        // Escape attempts in table / document names refused
        for bad in ["../item", "/etc/passwd", "item\\..\\x", "C:item", "item\0", "item/sub"] {
            assert!(dispatch(&game_dir, &mods, "en", &json!({"op": "kernel.save", "table": bad, "id": 0, "changes": {"power": 10}})).is_err());
            assert!(dispatch(&game_dir, &mods, "en", &json!({"op": "kernel.revert_table", "table": bad})).is_err());
        }
        for bad in [
            "scene:../etc",
            "scene:/etc/passwd",
            "scene:a\\b",
            "scene:a\0b",
            "battle:../x",
            "kernel:../item",
            "menu:../x",
            "macro:../x",
        ] {
            assert!(dispatch(&game_dir, &mods, "en", &json!({"op": "text.save", "id": bad, "changes": []})).is_err());
            assert!(dispatch(&game_dir, &mods, "en", &json!({"op": "text.revert", "id": bad, "key": ""})).is_err());
        }

        // Writing into game_dir refused
        assert!(dispatch(&game_dir, &game_dir, "en", &json!({"op": "kernel.save", "table": "item", "id": 0, "changes": {"power": 10}})).is_err());

        // Symlinked subdir under ffxu-editor/files/ refused on save & revert
        #[cfg(unix)]
        {
            let outside = root.join("outside");
            std::fs::create_dir_all(&outside).unwrap();
            let files_dir = editor_mod::editor_files_dir(&mods);
            std::fs::create_dir_all(&files_dir).unwrap();
            std::os::unix::fs::symlink(&outside, files_dir.join("ffx_ps2")).unwrap();
            assert!(dispatch(&game_dir, &mods, "en", &json!({"op": "kernel.save", "table": "item", "id": 0, "changes": {"power": 10}})).is_err());
            assert!(dispatch(&game_dir, &mods, "en", &json!({"op": "kernel.revert_table", "table": "item"})).is_err());
            assert!(std::fs::read_dir(&outside).unwrap().next().is_none(), "nothing written outside");
        }

        let _ = std::fs::remove_dir_all(&root);
    }
}
