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

/// Bytes of [`ffxu_message_windows`]' answer: a 12-byte head and 8 windows.
pub(crate) const WINDOWS_LEN: usize = 12 + 8 * WINDOW_LEN;
const WINDOW_LEN: usize = 32;

/// [`ffxu_message_windows`]' encoding of a frame's windows (see the header).
pub(crate) fn encode_windows(update: u32, text: &crate::message_text::FrameText) -> [u8; WINDOWS_LEN] {
    let mut out = [0u8; WINDOWS_LEN];
    out[0..4].copy_from_slice(&update.to_le_bytes());
    out[4..8].copy_from_slice(&text.albhed_letters.to_le_bytes());
    out[8] = u8::from(text.albhed_forced);
    for (i, f) in text.frames.iter().enumerate() {
        let at = 12 + i * WINDOW_LEN;
        out[at] = u8::from(f.known);
        out[at + 1] = u8::from(f.albhed);
        out[at + 2..at + 4].copy_from_slice(&f.kind.to_le_bytes());
        out[at + 4..at + 6].copy_from_slice(&f.state.to_le_bytes());
        out[at + 6..at + 8].copy_from_slice(&f.anchor.to_le_bytes());
        out[at + 8..at + 12].copy_from_slice(&f.openness.to_le_bytes());
        out[at + 12..at + 14].copy_from_slice(&f.pos_x.to_le_bytes());
        out[at + 14..at + 16].copy_from_slice(&f.pos_y.to_le_bytes());
        for (k, v) in f.rect.iter().enumerate() {
            out[at + 16 + 4 * k..at + 20 + 4 * k].copy_from_slice(&v.to_le_bytes());
        }
    }
    out
}

/// Lane B29: the message windows' frames and the Al Bhed letters of the held
/// snapshot `update` (native/include/ffx_unity_classic.h).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_message_windows(game: *mut Game, update: u32, out: *mut u8, cap: u32) -> i32 {
    unsafe {
        with_game(game, |g| {
            let Some(frame) = g.snapshots.as_ref() else {
                return -1;
            };
            if frame.current_state.as_deref().is_none_or(|s| s.update != update) {
                return -1;
            }
            let bytes = encode_windows(update, &frame.text);
            if !out.is_null() && cap as usize >= bytes.len() {
                // SAFETY: the caller supplies a writable buffer of cap bytes.
                std::ptr::copy_nonoverlapping(bytes.as_ptr(), out, bytes.len());
            }
            WINDOWS_LEN as i32
        })
    }
}

#[cfg(test)]
#[test]
fn config_kit_lines_use_tk_encoding_in_english_and_japanese() {
    use crate::classic::Classic;
    use std::path::Path;
    let Some(game) = std::env::var_os("FFX_GAME_DIR") else {
        crate::test_support::skipped("abi::message_text::config_kit_lines_use_tk_encoding_in_english_and_japanese");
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
