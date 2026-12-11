// Copyright (c) 2026 the gd-ffx contributors (Yutamago et al.)
// SPDX-License-Identifier: MIT OR Apache-2.0
// Ported from gd-ffx at dc64581 (rust/ffx-gd/src/game.rs's #[func]s): Godot
// Dictionaries and packed arrays become flat JSON and held buffers.

//! Sound replacement, movie commands, and mix diagnostics.
use super::classic::{archive_bytes, boundary, input, pending_json};
use super::{Buf, with_game, write_json};
use crate::{game::Game, media};
use serde_json::{Value, json};
use std::ffi::c_char;

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_audio_events(_: *mut Game, out: *mut Buf) -> i32 {
    boundary(0, || {
        if out.is_null() {
            return 0;
        }
        let bytes = media::take_audio()
            .into_iter()
            .flat_map(|e| {
                [
                    u32::from(e.kind),
                    u32::from(e.action),
                    e.cmd,
                    e.id,
                    e.args[0],
                    e.args[1],
                    e.args[2],
                    u32::from(e.replaced),
                ]
            })
            .flat_map(u32::to_le_bytes)
            .collect();
        unsafe { archive_bytes(out, bytes) }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_set_audio_replaced(
    _: *mut Game,
    kind: i64,
    ids: *const i32,
    count: u32,
) {
    boundary((), || {
        if let (Ok(k), Ok(ids)) = (u8::try_from(kind), unsafe { input(ids, count) }) {
            media::set_replaced(k, ids.iter().map(|id| id.cast_unsigned()));
        }
    });
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_audio_seen(_: *mut Game, kind: i64, out: *mut Buf) -> i32 {
    boundary(0, || {
        let seen = media::seen();
        let bytes = usize::try_from(kind)
            .ok()
            .and_then(|k| seen.get(k))
            .into_iter()
            .flatten()
            .flat_map(|&(id, n)| [id, n])
            .flat_map(u32::to_le_bytes)
            .collect();
        unsafe { archive_bytes(out, bytes) }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_movie_events(_: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    boundary(-1, || unsafe {
        pending_json("movie_events", buf, cap, || {
            Value::Array(media::take_movies().into_iter().map(|m| json!({
            "opened": m.action == 1, "name": m.name, "path": m.path, "player": m.player, "looping": m.looping, "seq": m.seq,
        })).collect()).to_string()
        })
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_movie_state(g: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    let s = unsafe {
        with_game(g, |g| {
            g.shared()
                .map(|sh| media::movie_state(&sh))
                .unwrap_or_default()
        })
    };
    boundary(-1, || unsafe { write_json(buf, cap, &movie_json(&s)) })
}

fn movie_json(s: &media::MovieState) -> Value {
    let k = s.skip;
    json!({
        "playing": s.playing, "frame": s.frame, "paused": s.paused, "ended": s.ended,
        "player": s.player, "id": s.id, "seq": s.seq,
        "skip_pending": k.pending, "skip_applied": k.applied, "skip_rejected": k.rejected,
        "skip_silenced_after": k.silenced_after, "skip_applied_after": k.applied_after,
        "skip_ended_after": k.ended_after, "skip_held": k.held, "skip_flushed": k.flushed,
        "skip_reads": k.reads, "skip_read_peak": k.read_peak,
        "read_level": media::movie_read_level(),
        "output_level": crate::game::BRIDGE.get().map_or(0.0, |b| b.audio.output_level()),
    })
}

#[unsafe(no_mangle)]
pub extern "C" fn ffxu_audio_mix_level(_: *mut Game) -> f64 {
    boundary(0.0, || f64::from(crate::platform::mix_level::level()))
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_audio_holds(g: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    let ([master, music, voice, sfx], music_held, voice_held) = unsafe {
        with_game(g, |g| {
            g.shared()
                .map(|s| media::fmod_volumes(&s))
                .unwrap_or_default()
        })
    };
    boundary(-1, || unsafe {
        // the player's levels (ffxu_set_audio_volume), -1 where the game's settings rule
        let levels = media::levels().map(|l| l.map_or(-1, i64::from));
        write_json(
            buf,
            cap,
            &json!({"master": master, "music": music, "voice": voice, "sfx": sfx, "music_held": music_held, "voice_held": voice_held, "levels": levels}),
        )
    })
}

#[unsafe(no_mangle)]
pub extern "C" fn ffxu_set_audio_volume(_: *mut Game, kind: i32, level: i32) -> i32 {
    boundary(0, || i32::from(media::set_volume(kind, level)))
}

#[unsafe(no_mangle)]
pub extern "C" fn ffxu_set_movie_muted(_: *mut Game, on: i32) {
    media::set_movie_muted(on != 0);
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_movie_skip(g: *mut Game, player: u32, seq: u32) -> i32 {
    boundary(0, || unsafe {
        with_game(g, |g| {
            i32::from(
                g.shared()
                    .is_some_and(|s| media::request_skip(&s, player, seq)),
            )
        })
    })
}

/// Import a stock WebM by basename into the classic cache. Its read is registered by
/// its file with every other stock movie read (lane B229): never two reads of one file
/// at a time. A read of a file another read is still copying waits up to the unwatched
/// read bound (lane B234) for that one to end, failing with -1 ("timed out waiting for
/// another read: ...") if it does not finish in time.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_import_movie(name: *const c_char, buf: *mut c_char, cap: u32) -> i32 {
    boundary(-1, || unsafe {
        let name = match super::string(name) {
            Ok(name) => name,
            Err(e) => return super::write_error(buf, cap, e),
        };
        match crate::classic::classic().import_movie(name) {
            Ok(path) => super::write_text(buf, cap, &path.to_string_lossy()),
            Err(e) => super::write_error(buf, cap, &e),
        }
    })
}

/// Lane B226: as `ffxu_import_movie`, a read the player watches by its own number `ask`
/// (`ffxu_movie_read`, `ffxu_movie_read_cancel`). A movie another read, watched or not, is
/// still copying fails at once (-1, "already being read: ..."), as does a read that was
/// cancelled.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_import_movie_watched(
    ask: u64,
    name: *const c_char,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    boundary(-1, || unsafe {
        let name = match super::string(name) {
            Ok(name) => name,
            Err(e) => return super::write_error(buf, cap, e),
        };
        match crate::classic::classic().import_movie_watched(ask, name) {
            Ok(path) => super::write_text(buf, cap, &path.to_string_lossy()),
            Err(e) => super::write_error(buf, cap, &e),
        }
    })
}

/// Lane B226: the stock movie read of ask `ask` as "done,total,going,running,most": its bytes
/// read and of how many, whether it is going on (1 or 0), and of every stock movie read how many
/// run now and the most that ran at once. The text's length, or -1.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_movie_read(ask: u64, buf: *mut c_char, cap: u32) -> i32 {
    boundary(-1, || {
        let p = crate::classic::classic().movie_read(ask);
        // SAFETY: the caller supplies a writable buffer of cap bytes.
        unsafe {
            super::write_text(
                buf,
                cap,
                &format!(
                    "{},{},{},{},{}",
                    p.done,
                    p.total,
                    i32::from(p.going),
                    p.running,
                    p.most
                ),
            )
        }
    })
}

/// Lane B226: tells the stock movie read of ask `ask` to end at its next block: 1 when it is
/// going on (told to), 0 otherwise.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_movie_read_cancel(ask: u64) -> i32 {
    boundary(0, || i32::from(crate::classic::classic().cancel_movie_read(ask)))
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ptr::null_mut;

    #[test]
    fn a_movie_import_says_why_it_failed() {
        let mut buf = [0 as c_char; 256];
        // Use a nonexistent movie name: when FFX_GAME_DIR is set (tools/native.sh test),
        // abi::classic::tests::archive_abi_reads_besaid_and_tidus may open the global classic
        // library in parallel. Either way the import fails with -1 and writes why into buf.
        let n = unsafe { ffxu_import_movie(c"no_such_movie_ffxu".as_ptr(), buf.as_mut_ptr(), 256) };
        assert_eq!(n, -1);
        let why = unsafe { std::ffi::CStr::from_ptr(buf.as_ptr()) }.to_str().unwrap();
        assert!(
            why == "the classic library is not open" || why.contains("no_such_movie_ffxu"),
            "unexpected failure reason: {why}"
        );
        let n = unsafe { ffxu_import_movie(std::ptr::null(), buf.as_mut_ptr(), 256) };
        assert_eq!(n, -1);
    }

    /// Lane B226: a stock movie read is told as text (five numbers, nothing going on for an ask that was
    /// never made), and no ask that was never made is told to end.
    #[test]
    fn a_movie_read_is_told_in_five_numbers() {
        let mut buf = [0 as c_char; 128];
        let n = ffxu_movie_read(u64::MAX, buf.as_mut_ptr(), 128);
        assert!(n > 0, "the read's text is written");
        let text = unsafe { std::ffi::CStr::from_ptr(buf.as_ptr()) }
            .to_str()
            .unwrap();
        let fields: Vec<&str> = text.split(',').collect();
        assert_eq!(fields.len(), 5, "{text}");
        for f in &fields {
            f.parse::<u64>().unwrap_or_else(|e| panic!("{f}: {e}"));
        }
        assert_eq!(fields[2], "0", "an ask that was never made is not going on: {text}");
        assert_eq!(ffxu_movie_read_cancel(u64::MAX), 0, "no read is told to end");
        let n = ffxu_movie_read(0, std::ptr::null_mut(), 0);
        assert_eq!(n, 9, "\"0,0,0,0,0\" without a buffer: no byte of an ask that was never made");
        // an ask needs its number (the global classic library may be open in another test or not)
        let mut why = [0 as c_char; 256];
        let n = unsafe { ffxu_import_movie_watched(0, c"no_such_movie_ffxu".as_ptr(), why.as_mut_ptr(), 256) };
        assert_eq!(n, -1);
        let text = unsafe { std::ffi::CStr::from_ptr(why.as_ptr()) }.to_str().unwrap();
        assert_eq!(text, "a watched read needs a number other than 0");
    }

    #[test]
    fn a_skip_needs_a_game() {
        assert_eq!(unsafe { ffxu_request_movie_skip(null_mut(), 0x1038, 1) }, 0);
    }

    #[test]
    fn audio_levels_are_set_and_read_back_through_the_holds() {
        let holds = || {
            let mut buf = [0 as c_char; 512];
            let n = unsafe { ffxu_audio_holds(null_mut(), buf.as_mut_ptr(), 512) };
            assert!(n > 0);
            let text = unsafe { std::ffi::CStr::from_ptr(buf.as_ptr()) };
            serde_json::from_slice::<Value>(text.to_bytes()).unwrap()
        };
        assert_eq!(ffxu_set_audio_volume(null_mut(), 1, 35), 1);
        assert_eq!(ffxu_set_audio_volume(null_mut(), 3, 100), 1);
        assert_eq!(ffxu_set_audio_volume(null_mut(), 0, 0), 1);
        // rejected: no change
        assert_eq!(ffxu_set_audio_volume(null_mut(), 2, 101), 0);
        assert_eq!(ffxu_set_audio_volume(null_mut(), 4, 10), 0);
        assert_eq!(ffxu_set_audio_volume(null_mut(), -1, 10), 0);
        assert_eq!(holds()["levels"], json!([0, 35, -1, 100]));
        assert_eq!(ffxu_set_audio_volume(null_mut(), 2, 60), 1);
        assert_eq!(holds()["levels"], json!([0, 35, 60, 100]));
    }
}
