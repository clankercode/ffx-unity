// SPDX-License-Identifier: MIT OR Apache-2.0
//! Setup work has no Game handle and may run on a dedicated worker.
use super::classic::{archive_bytes, boundary};
use super::{Buf, string};
use ffx_import::setup::{FULL_CACHE_BYTES, ON_DEMAND_START_BYTES, check_game};
use serde_json::json;
use std::ffi::c_char;
use std::path::Path;

pub type Progress = Option<extern "C" fn(stage: u32, done: u64, total: u64)>;

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_game_check(
    game: *const c_char,
    cache: *const c_char,
    progress: Progress,
    out: *mut Buf,
) -> i32 {
    boundary(0, || {
        let (Ok(game), Ok(cache)) = (unsafe { string(game) }, unsafe { string(cache) }) else {
            return 0;
        };
        if game.is_empty() || cache.is_empty() || out.is_null() {
            return 0;
        }
        let check = check_game(Path::new(game), Some(Path::new(cache)), |p| {
            if let Some(call) = progress {
                call(p.stage as u32, p.done, p.total);
            }
        });
        let (archive_entries, archive_error) = match check.archive {
            Ok(n) => (n, String::new()),
            Err(e) => (0, e),
        };
        let (sha256, executable_error) = match check.executable {
            Ok(exe) if exe.supported => (exe.hash, String::new()),
            Ok(exe) => (exe.hash, "This copy of FFX.exe is a different version. In Steam, choose Verify integrity of game files.".into()),
            Err(e) => (String::new(), e),
        };
        let (available, volume, on_demand, full, cache_error) = match check.cache {
            Ok(Some(space)) => (
                space.available, space.volume.to_string_lossy().into_owned(),
                space.enough(false), space.enough(true), String::new(),
            ),
            _ => (0, String::new(), false, false, "Could not check space for the cache. Choose an accessible data folder with --data-dir.".into()),
        };
        let cache_error = if cache_error.is_empty() && archive_error.is_empty() {
            let data = Path::new(cache)
                .parent()
                .unwrap_or_else(|| Path::new(cache));
            if ffx_import::cache_directory(data, Path::new(game)).is_err()
                || ffx_import::cache_directory(Path::new(cache), Path::new(game)).is_err()
                || data
                    .components()
                    .any(|p| p.as_os_str().eq_ignore_ascii_case("userdata"))
            {
                "Choose a data folder outside Steam and the game folder with --data-dir.".to_owned()
            } else {
                cache_error
            }
        } else {
            cache_error
        };
        // lane B166 (B156 follow-up): first run notices stale or missing rig maps
        let rigs = ffx_import::rig::rig_cache_status_for_game(Path::new(cache), Some(Path::new(game)));
        let result = json!({
            "rigMaps": rigs.describe(), "rigMapsOk": rigs.ok(),
            "archiveEntries": archive_entries, "archiveError": archive_error,
            "sha256": sha256, "executableError": executable_error, "startupError": check.startup_error.unwrap_or_default(),
            "availableBytes": available, "cacheVolume": volume, "cacheError": cache_error,
            "onDemandBytes": ON_DEMAND_START_BYTES, "fullBytes": FULL_CACHE_BYTES,
            "onDemand": on_demand, "full": full, "cacheFormat": ffx_import::FORMAT,
        });
        // SAFETY: The caller supplies one writable result slot, checked above.
        unsafe { archive_bytes(out, result.to_string().into_bytes()) }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_setup_classic_open(
    game: *const c_char,
    cache: *const c_char,
    out: *mut Buf,
) -> i32 {
    boundary(0, || {
        let (Ok(game), Ok(cache)) = (unsafe { string(game) }, unsafe { string(cache) }) else {
            return 0;
        };
        let error = crate::classic::classic()
            .open(Path::new(game), cache.into())
            .err()
            .unwrap_or_default();
        unsafe { archive_bytes(out, json!({"error": error}).to_string().into_bytes()) }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_setup_import_all(
    game: *const c_char,
    cache: *const c_char,
    progress: Progress,
    out: *mut Buf,
) -> i32 {
    boundary(0, || {
        let (Ok(game), Ok(cache)) = (unsafe { string(game) }, unsafe { string(cache) }) else {
            return 0;
        };
        let result =
            ffx_import::setup::import_all(Path::new(game), Path::new(cache), |done, total| {
                if let Some(call) = progress {
                    call(4, done, total);
                }
            });
        unsafe {
            archive_bytes(
                out,
                json!({ "error": result.err().unwrap_or_default() })
                    .to_string()
                    .into_bytes(),
            )
        }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_progress(
    requested: *mut u64,
    finished: *mut u64,
    output_bytes: *mut u64,
) -> i32 {
    boundary(0, || {
        let (queued, done, bytes) = crate::classic::classic().progress();
        for (slot, value) in [(requested, queued), (finished, done), (output_bytes, bytes)] {
            if !slot.is_null() {
                unsafe { slot.write(value) };
            }
        }
        1
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::CString;

    fn check(game: &Path) -> serde_json::Value {
        let dir = CString::new(game.to_str().unwrap()).unwrap();
        let mut out = Buf::default();
        assert_eq!(
            unsafe { ffxu_game_check(dir.as_ptr(), dir.as_ptr(), None, &mut out) },
            1
        );
        serde_json::from_slice(unsafe { std::slice::from_raw_parts(out.ptr, out.len as usize) })
            .unwrap()
    }

    #[test]
    fn game_check_returns_json_for_a_missing_game() {
        let missing = Path::new(env!("CARGO_MANIFEST_DIR")).join("../../.scratch/b8/no-such-game");
        let result = check(&missing);
        assert!(
            result["archiveError"]
                .as_str()
                .unwrap()
                .contains("FFX_Data.vbf")
        );
        assert!(
            result["executableError"]
                .as_str()
                .unwrap()
                .contains("FFX.exe")
        );
        assert!(!missing.exists());
    }

    #[test]
    fn game_check_accepts_the_supported_copy_when_supplied() {
        let Some(game) = std::env::var_os("FFX_GAME_DIR") else {
            crate::test_support::skipped("abi::setup::game_check_accepts_the_supported_copy_when_supplied");
            return;
        };
        let result = check(Path::new(&game));
        assert_eq!(result["archiveError"], "");
        assert_eq!(result["executableError"], "");
        assert!(result["archiveEntries"].as_u64().unwrap() > 0);
    }
}
