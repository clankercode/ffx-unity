// Copyright (c) 2026 the gd-ffx contributors (Yutamago et al.)
// SPDX-License-Identifier: MIT OR Apache-2.0
// Ported from gd-ffx at dc64581 (rust/ffx-gd/src/game.rs's #[func]s): Godot
// Dictionaries and packed arrays become flat JSON and held buffers.

//! Native PC menu requests, opening controls, and Flash timeline inspection.
use super::classic::{archive_bytes, boundary, pending_json};
use super::{Buf, set_native_opening, string, with_game, write_error, write_json};
use crate::{classic::classic, esc, flash, game::Game};
use ffx_import::flash::Matrix;
use serde_json::{Value, json};
use std::cell::Cell;
use std::ffi::c_char;
use std::sync::Arc;

thread_local! {
    static SERIALIZED_CALLS: Cell<usize> = const { Cell::new(0) };
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_parameters_enabled(g: *mut Game) -> i32 {
    unsafe { with_game(g, |_| i32::from(esc::enabled())) }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_parameters_request(g: *mut Game, action: i32) -> i64 {
    unsafe {
        with_game(g, |g| {
            // Lane B601: the boosters write the save block, which is another player's now.
            if crate::save_borrow::refuses(crate::save_borrow::Writer::Boosters) {
                g.fail(crate::save_borrow::NOT_WHILE_BORROWED);
                return 0;
            }
            if !g.is_paused() {
                return 0;
            }
            let ticket = esc::request(action);
            if ticket == 0 {
                return 0;
            }
            if !g.enqueue_boundary_job(|exec| {
                if esc::drain_requests(exec, true) {
                    Ok("PC menu parameter applied".into())
                } else {
                    Err("PC menu parameter unavailable".into())
                }
            }) {
                esc::reject(ticket);
                return 0;
            }
            ticket
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_parameters_result(g: *mut Game, ticket: i64) -> i64 {
    unsafe { with_game(g, |_| esc::result(ticket)) }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_pc_menu_close(g: *mut Game) {
    unsafe { with_game(g, |_| esc::close()) }
}

#[unsafe(no_mangle)]
pub extern "C" fn ffxu_set_native_opening(_: *mut Game, on: i32) {
    set_native_opening(on != 0);
}

#[unsafe(no_mangle)]
pub extern "C" fn ffxu_opening_finish(_: *mut Game) {
    flash::finish_opening();
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_opening_state(_: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    boundary(-1, || {
        let s = flash::opening_state();
        unsafe {
            write_json(
                buf,
                cap,
                &json!({"waiting": s & flash::O_WAITING != 0, "finish_sent": s & flash::O_FINISH_SENT != 0, "ended": s & flash::O_ENDED != 0, "timed_out": s & flash::O_TIMED_OUT != 0}),
            )
        }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_flash_movies(_: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    boundary(-1, || {
        let list = json!(
            flash::movies()
                .into_iter()
                .map(|m| json!({"name": m.name, "seq": m.seq, "draws": m.draws}))
                .collect::<Vec<_>>()
        );
        unsafe { write_json(buf, cap, &list) }
    })
}

#[unsafe(no_mangle)]
pub extern "C" fn ffxu_flash_calls_pending(_: *mut Game) -> i64 {
    boundary(0, || {
        let total = flash::pending().saturating_add(SERIALIZED_CALLS.get());
        i64::try_from(total).unwrap_or(i64::MAX)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_flash_calls(_: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    boundary(-1, || unsafe {
        let n = pending_json("flash_calls", buf, cap, || {
            let (calls, dropped) = flash::take_calls();
            SERIALIZED_CALLS.set(calls.len());
            let calls: Vec<_> = calls.into_iter().map(|c| json!({"movie": c.movie, "seq": c.seq, "function": c.function, "args": c.args})).collect();
            json!({"calls": calls, "dropped": dropped}).to_string()
        });
        if n >= 0 && !buf.is_null() && cap > n.unsigned_abs() {
            SERIALIZED_CALLS.set(0);
        }
        n
    })
}

unsafe fn movie(
    name: *const c_char,
) -> Result<Option<Arc<ffx_import::flash::Movie>>, &'static str> {
    Ok(classic().flash_movie(unsafe { string(name)? }))
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_flash_info(
    _: *mut Game,
    name: *const c_char,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    boundary(-1, || match unsafe { movie(name) } {
        Ok(m) => unsafe {
            write_json(buf, cap, &m.map_or_else(|| json!({}), |m| json!({"width": m.width, "height": m.height, "fps": m.fps, "frames": m.frames(0)})))
        },
        Err(e) => unsafe { write_error(buf, cap, e) },
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_flash_symbols(
    _: *mut Game,
    name: *const c_char,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    boundary(-1, || match unsafe { movie(name) } {
        Ok(m) => {
            let symbols = m.map_or_else(Vec::new, |m| m.symbols().into_iter().map(|s| {
                let labels: Vec<_> = s.labels.into_iter().map(|(name, frame)| json!({"name": name, "frame": frame})).collect();
                json!({"id": s.id, "kind": s.kind.name(), "class": s.class, "frames": s.frames, "labels": labels})
            }).collect());
            unsafe { write_json(buf, cap, &Value::Array(symbols)) }
        }
        Err(e) => unsafe { write_error(buf, cap, e) },
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_flash_render(
    _: *mut Game,
    name: *const c_char,
    id: i64,
    frame: i64,
    x: f64,
    y: f64,
    _width: i64,
    _height: i64,
    scale: f64,
    out: *mut Buf,
) -> i32 {
    boundary(0, || {
        let mut bytes = Vec::new();
        if let (Ok(Some(m)), Ok(id), Ok(frame)) = (
            unsafe { movie(name) },
            u16::try_from(id),
            u32::try_from(frame),
        ) && x.is_finite()
            && y.is_finite()
            && scale.is_finite()
            && scale > 0.0
        {
            let to = Matrix::scale(scale).then(&Matrix {
                tx: -x,
                ty: -y,
                ..Matrix::IDENTITY
            });
            bytes = Value::Array(m.draw_items(id, frame, &to))
                .to_string()
                .into_bytes();
        }
        unsafe { archive_bytes(out, bytes) }
    })
}

#[repr(C)]
#[derive(Default)]
pub struct Rect {
    x: f64,
    y: f64,
    width: f64,
    height: f64,
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_flash_bounds(
    _: *mut Game,
    name: *const c_char,
    id: i64,
    frame: i64,
    out: *mut Rect,
) -> i32 {
    boundary(0, || {
        let Some(out) = (unsafe { out.as_mut() }) else {
            return 0;
        };
        *out = Rect::default();
        let Some((x, y, x1, y1)) = (|| {
            unsafe { movie(name) }.ok()??.bounds(
                u16::try_from(id).ok()?,
                u32::try_from(frame).ok()?,
                &Matrix::IDENTITY,
            )
        })() else {
            return 0;
        };
        *out = Rect {
            x,
            y,
            width: x1 - x,
            height: y1 - y,
        };
        1
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_flash_class(
    _: *mut Game,
    movie_name: *const c_char,
    name: *const c_char,
) -> i64 {
    boundary(-1, || {
        (|| {
            unsafe { movie(movie_name) }
                .ok()??
                .class(unsafe { string(name) }.ok()?)
        })()
        .map_or(-1, i64::from)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_flash_label(
    _: *mut Game,
    name: *const c_char,
    id: i64,
    label: *const c_char,
) -> i64 {
    boundary(-1, || {
        (|| {
            unsafe { movie(name) }
                .ok()??
                .label(u16::try_from(id).ok()?, unsafe { string(label) }.ok()?)
        })()
        .map_or(-1, i64::from)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_flash_alphas(
    _: *mut Game,
    name: *const c_char,
    depth: i64,
    out: *mut Buf,
) -> i32 {
    boundary(0, || {
        #[allow(clippy::cast_possible_truncation)]
        let bytes = unsafe { movie(name) }
            .ok()
            .flatten()
            .map_or_else(Vec::new, |m| {
                (1..=m.frames(0))
                    .flat_map(|f| {
                        m.display_list(0, f)
                            .iter()
                            .find(|i| i64::from(i.depth) == depth)
                            .map_or(0.0, |i| i.cx.mul[3] as f32)
                            .to_le_bytes()
                    })
                    .collect()
            });
        unsafe { archive_bytes(out, bytes) }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_flash_bitmap(
    _: *mut Game,
    name: *const c_char,
    id: i64,
    pixels: *mut Buf,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    boundary(-1, || {
        let m = match unsafe { movie(name) } {
            Ok(m) => m,
            Err(e) => return unsafe { write_error(buf, cap, e) },
        };
        let bitmap = m.as_ref().and_then(|m| m.bitmap(u16::try_from(id).ok()?));
        let (value, bytes) = bitmap.map_or_else(
            || (json!({}), Vec::new()),
            |p| {
                (
                    json!({"width": p.width, "height": p.height}),
                    p.rgba.clone(),
                )
            },
        );
        unsafe {
            archive_bytes(pixels, bytes);
            write_json(buf, cap, &value)
        }
    })
}
