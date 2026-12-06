// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B134, enemy-editor): C ABI for boot-time file mods and live file overrides.
//
// Header block: native/include/ffx_unity_mods.h.

use std::ffi::c_char;
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::path::PathBuf;

use super::{string, write_error, write_json};

/// Configures boot-time file mods before `ffxu_start`.
/// `roots_json` and `enabled_ids_json` are UTF-8 JSON arrays of strings (or NULL/empty for none).
/// `allow_live_overlay` is 1 when live overrides (editor saves / Lua API v3) should be hooked.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_configure_mods(
    roots_json: *const c_char,
    enabled_ids_json: *const c_char,
    allow_live_overlay: i32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let roots = if roots_json.is_null() {
            Vec::new()
        } else {
            let Ok(text) = (unsafe { string(roots_json) }) else {
                return 0;
            };
            if text.is_empty() {
                Vec::new()
            } else {
                let Ok(list) = serde_json::from_str::<Vec<String>>(text) else {
                    return 0;
                };
                list.into_iter().map(PathBuf::from).collect()
            }
        };
        let ids = if enabled_ids_json.is_null() {
            Vec::new()
        } else {
            let Ok(text) = (unsafe { string(enabled_ids_json) }) else {
                return 0;
            };
            if text.is_empty() {
                Vec::new()
            } else {
                let Ok(list) = serde_json::from_str::<Vec<String>>(text) else {
                    return 0;
                };
                list
            }
        };
        crate::file_mods::configure(roots, ids, allow_live_overlay != 0);
        1
    }))
    .unwrap_or(0)
}

/// Summary of loaded boot-time file mods and active live overrides as UTF-8 JSON.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_file_mods_summary(buf: *mut c_char, cap: u32) -> i32 {
    catch_unwind(AssertUnwindSafe(|| unsafe {
        write_json(buf, cap, &crate::file_mods::summary_json())
    }))
    .unwrap_or(-1)
}

/// Registers a live file override owned by Lua mod `owner`. Returns 1 on success, negative on error.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_mod_override_file(
    owner: *const c_char,
    archive_path: *const c_char,
    host_path: *const c_char,
    error: *mut c_char,
    cap: u32,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (owner, archive, host) = match unsafe { (string(owner), string(archive_path), string(host_path)) } {
            (Ok(o), Ok(a), Ok(h)) => (o, a, h),
            _ => return unsafe { write_error(error, cap, "missing UTF-8 argument") },
        };
        match crate::file_mods::set_lua_override(owner, archive, PathBuf::from(host)) {
            Ok(()) => 1,
            Err(e) => unsafe { write_error(error, cap, &e) },
        }
    }))
    .unwrap_or(-1)
}

/// Removes one live file override owned by `owner`. Returns 1 if removed, 0 otherwise.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_mod_clear_override(
    owner: *const c_char,
    archive_path: *const c_char,
) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let (Ok(owner), Ok(archive)) = (unsafe { string(owner) }, unsafe { string(archive_path) }) else {
            return 0;
        };
        i32::from(crate::file_mods::clear_lua_override(owner, archive))
    }))
    .unwrap_or(0)
}

/// Removes every live file override owned by `owner`. Returns the number removed.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_mod_clear_owner_overrides(owner: *const c_char) -> i32 {
    catch_unwind(AssertUnwindSafe(|| {
        let Ok(owner) = (unsafe { string(owner) }) else {
            return 0;
        };
        i32::try_from(crate::file_mods::clear_lua_owner(owner)).unwrap_or(i32::MAX)
    }))
    .unwrap_or(0)
}
