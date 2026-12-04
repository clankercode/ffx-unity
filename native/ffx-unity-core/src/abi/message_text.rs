use std::ffi::c_char;

use super::{classic::boundary, string, with_game, write_error, write_text};
use crate::{classic::classic, game::Game};

pub(crate) enum LocEncoding {
    GameCode,
    Utf8,
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_localized_text(
    _: *mut Game,
    index: u32,
    language: *const c_char,
    encoding: u32,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    boundary(-1, || {
        let kind = match encoding {
            0 => LocEncoding::GameCode,
            1 => LocEncoding::Utf8,
            _ => return unsafe { write_error(buf, cap, "unknown localization encoding") },
        };
        let language = match unsafe { string(language) } {
            Ok(s) => s,
            Err(e) => return unsafe { write_error(buf, cap, e) },
        };
        let value = classic()
            .loc_text_for(language, index, kind)
            .unwrap_or_default();
        unsafe { write_text(buf, cap, &value) }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_message_text(
    game: *mut Game,
    update: u32,
    window: u32,
    language: *const c_char,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    unsafe {
        with_game(game, |g| {
            let Ok(language) = string(language) else {
                return -1;
            };
            let Some(frame) = g.snapshots.as_ref() else {
                return -1;
            };
            let Some(snap) = frame
                .current_state
                .as_deref()
                .filter(|s| s.update == update)
            else {
                return -1;
            };
            let text = if window == u32::MAX {
                frame.text.battle_help.as_deref().unwrap_or_default()
            } else if window == u32::MAX - 1 {
                frame.text.battle_status.as_deref().unwrap_or_default()
            } else {
                let Some(m) = snap.messages.iter().find(|m| u32::from(m.window) == window) else {
                    return -1;
                };
                frame.text.windows[window as usize]
                    .as_deref()
                    .unwrap_or(&m.text)
            };
            if text.is_empty() {
                return write_text(buf, cap, "");
            }
            let Some(value) = classic().decode_display(language, text) else {
                return -1;
            };
            write_text(buf, cap, &value)
        })
    }
}

#[cfg(test)]
#[test]
fn config_kit_lines_use_tk_encoding_in_english_and_japanese() {
    use crate::classic::Classic;
    use std::path::Path;
    let Some(game) = std::env::var_os("FFX_GAME_DIR") else {
        eprintln!("skipping archive test: FFX_GAME_DIR is unset");
        return;
    };
    let cache = Path::new(env!("CARGO_MANIFEST_DIR"))
        .parent()
        .unwrap()
        .parent()
        .unwrap()
        .join(".scratch/b13/loc-cache");
    let content = Classic::default();
    content.open(Path::new(&game), cache).unwrap();
    for (language, rows) in [
        ("us", ["Music", "Arranged", "Original"]),
        ("jp", ["ＢＧＭ設定", "アレンジ", "オリジナル"]),
    ] {
        for (id, want) in [0x1cd, 0x1d0, 0x1ce].into_iter().zip(rows) {
            assert_eq!(
                content
                    .loc_text_for(language, id, LocEncoding::GameCode)
                    .as_deref(),
                Some(want)
            );
        }
    }
}
