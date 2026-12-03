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
            "opened": m.action == 1, "name": m.name, "path": m.path, "player": m.player, "looping": m.looping,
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
    boundary(-1, || unsafe {
        write_json(
            buf,
            cap,
            &json!({"playing": s.playing, "frame": s.frame, "paused": s.paused, "ended": s.ended, "player": s.player, "id": s.id}),
        )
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
        write_json(
            buf,
            cap,
            &json!({"master": master, "music": music, "voice": voice, "sfx": sfx, "music_held": music_held, "voice_held": voice_held}),
        )
    })
}

#[unsafe(no_mangle)]
pub extern "C" fn ffxu_set_movie_muted(_: *mut Game, on: i32) {
    media::set_movie_muted(on != 0);
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_request_movie_skip(g: *mut Game, player: u32) -> i32 {
    boundary(0, || unsafe {
        with_game(g, |g| {
            i32::from(g.shared().is_some_and(|s| media::request_skip(&s, player)))
        })
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_import_movie(name: *const c_char, buf: *mut c_char, cap: u32) -> i32 {
    boundary(-1, || unsafe {
        let name = super::string(name).unwrap_or_default();
        let path = crate::classic::classic()
            .import_movie(name)
            .unwrap_or_default();
        super::write_text(buf, cap, &path.to_string_lossy())
    })
}
