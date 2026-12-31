// Copyright (c) 2026 the gd-ffx contributors (Yutamago et al.)
// SPDX-License-Identifier: MIT OR Apache-2.0
// Ported from gd-ffx at dc64581 (rust/ffx-gd/src/game.rs's #[func]s): Godot
// Dictionaries and packed arrays become flat JSON and held buffers.

//! Classic archive, binary snapshot, and catalogue entry points.
use super::{Buf, string, with_game, write_error, write_json, write_text};
use crate::classic::{Kind, TextureAsk, classic};
use crate::game::Game;
use serde_json::{Value, json};
use std::cell::RefCell;
use std::ffi::c_char;
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::path::{Path, PathBuf};

thread_local! {
    static ARCHIVE_BYTES: RefCell<Vec<u8>> = const { RefCell::new(Vec::new()) };
    static ARCHIVE_PENDING: RefCell<std::collections::HashMap<&'static str, String>> = RefCell::default();
    // Why the last classic_open failed: readable before start (NULL g).
    static OPEN_ERROR: RefCell<String> = const { RefCell::new(String::new()) };
}

pub(crate) fn boundary<R>(fallback: R, f: impl FnOnce() -> R) -> R {
    catch_unwind(AssertUnwindSafe(f)).unwrap_or(fallback)
}

// A zero-length input may have a null pointer.
pub(super) unsafe fn input<'a, T>(ptr: *const T, len: u32) -> Result<&'a [T], &'static str> {
    if len == 0 {
        return Ok(&[]);
    }
    if ptr.is_null()
        || !ptr.is_aligned()
        || (len as usize) > isize::MAX as usize / std::mem::size_of::<T>()
    {
        return Err("invalid input array");
    }
    // SAFETY: The caller supplies len initialized elements for the duration of the call.
    Ok(unsafe { std::slice::from_raw_parts(ptr, len as usize) })
}

unsafe fn strings<'a>(ptr: *const *const c_char, count: u32) -> Result<Vec<&'a str>, &'static str> {
    unsafe { input(ptr, count)? }
        .iter()
        .map(|&s| unsafe { string(s) })
        .collect()
}

pub(super) unsafe fn archive_bytes(out: *mut Buf, bytes: Vec<u8>) -> i32 {
    // SAFETY: The caller supplies a writable result pointer, or null.
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    ARCHIVE_BYTES.with_borrow_mut(|held| {
        *held = bytes;
        *out = Buf::from_slice(held);
        i32::from(!out.ptr.is_null())
    })
}

pub(super) unsafe fn pending_json(
    key: &'static str,
    buf: *mut c_char,
    cap: u32,
    drain: impl FnOnce() -> String,
) -> i32 {
    ARCHIVE_PENDING.with_borrow_mut(|pending| {
        let text = pending.entry(key).or_insert_with(drain);
        let n = unsafe { write_text(buf, cap, text) };
        if n >= 0 && !buf.is_null() && cap > n.unsigned_abs() {
            pending.remove(key);
        }
        n
    })
}

fn ask(kind: &str, name: &str, face: i64) -> Option<TextureAsk> {
    match kind {
        "face" => Some(TextureAsk::Face(name.into(), usize::try_from(face).ok()?)),
        "runtime" => Some(TextureAsk::Runtime(name.into())),
        _ => None,
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_open(
    g: *mut Game,
    game_dir: *const c_char,
    cache: *const c_char,
) -> i32 {
    boundary(0, || {
        let result = (|| {
            let dir = unsafe { string(game_dir)? };
            let cache = unsafe { string(cache)? };
            classic().open(Path::new(dir), PathBuf::from(cache))
        })();
        match result {
            Ok(()) => {
                ARCHIVE_PENDING.with_borrow_mut(|p| {
                    p.remove("classic_finished");
                    p.remove("textures_finished");
                });
                FINISHED_PIXELS.with_borrow_mut(Vec::clear);
                OPEN_ERROR.with_borrow_mut(String::clear);
                1
            }
            Err(e) => {
                let e = format!("classic importer: {e}");
                unsafe { with_game(g, |g| g.fail(&e)) };
                OPEN_ERROR.set(e);
                0
            }
        }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_request(
    _: *mut Game,
    kind: *const c_char,
    name: *const c_char,
) -> i32 {
    boundary(0, || {
        let (Ok(kind), Ok(name)) = (unsafe { string(kind) }, unsafe { string(name) }) else {
            return 0;
        };
        i32::from(Kind::parse(kind).is_some_and(|k| classic().request(k, name)))
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_finished(_: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    boundary(-1, || unsafe {
        pending_json("classic_finished", buf, cap, || {
            Value::Array(
                classic()
                    .finished()
                    .into_iter()
                    .map(|d| {
                        let (path, error) = match d.result {
                            Ok(path) => (path.to_string_lossy().into_owned(), String::new()),
                            Err(e) => (String::new(), e),
                        };
                        json!({"kind": d.kind.name(), "name": d.name, "path": path, "error": error})
                    })
                    .collect(),
            )
            .to_string()
        })
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_map_exits(_: *mut Game, map: i64, buf: *mut c_char, cap: u32) -> i32 {
    boundary(-1, || {
        let value = u16::try_from(map).ok().and_then(|m| classic().map_exits(m)).map_or_else(
            || json!({"ready": false}),
            |x| json!({"ready": true, "level": x.level, "maps": x.exits.iter().map(|(m, _)| m).collect::<Vec<_>>(), "levels": x.exits.iter().map(|(_, l)| l).collect::<Vec<_>>()}),
        );
        unsafe { write_json(buf, cap, &value) }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_encounter_maps(g: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    let encounters = unsafe {
        with_game(g, |g| {
            g.shared().and_then(|s| crate::encounters::current(&s))
        })
    };
    boundary(-1, || {
        let value = encounters.map_or_else(
            || json!({"ready": false}),
            |(map, groups)| {
                let groups: Vec<_> = groups
                    .into_iter()
                    .map(|g| {
                        let level = crate::encounters::level_of(&g.file).unwrap_or_default();
                        json!({"map": g.map, "rate": g.rate, "file": g.file, "level": level})
                    })
                    .collect();
                json!({"ready": true, "map": map, "groups": groups})
            },
        );
        unsafe { write_json(buf, cap, &value) }
    })
}

// Generate checked UTF-8 argument adapters. Archive queries may be called preboot.
macro_rules! text_call {
    ($symbol:ident($($arg:ident: $ty:ty),*); $($s:ident),*; $result:expr) => {
        #[unsafe(no_mangle)]
        pub unsafe extern "C" fn $symbol(_: *mut Game, $($arg: $ty,)* $($s: *const c_char,)* buf: *mut c_char, cap: u32) -> i32 {
            boundary(-1, || {
                $(let $s = match unsafe { string($s) } {
                    Ok(s) => s,
                    Err(e) => return unsafe { write_error(buf, cap, e) },
                };)*
                let text: String = $result;
                unsafe { write_text(buf, cap, &text) }
            })
        }
    };
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_decode_text(
    _: *mut Game,
    text: *const u8,
    len: u32,
    language: *const c_char,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    boundary(-1, || {
        let result = (|| {
            Ok::<_, &'static str>(
                classic()
                    .decode_for_display(unsafe { string(language)? }, unsafe { input(text, len)? })
                    .unwrap_or_default(),
            )
        })();
        match result {
            Ok(s) => unsafe { write_text(buf, cap, &s) },
            Err(e) => unsafe { write_error(buf, cap, e) },
        }
    })
}

text_call!(ffxu_kernel_name(id: i64); language; u16::try_from(id).ok().and_then(|id| classic().kernel_name(language, id)).unwrap_or_default());
text_call!(ffxu_kernel_help(id: i64); language; u16::try_from(id).ok().and_then(|id| classic().kernel_help(language, id)).unwrap_or_default());
text_call!(ffxu_grid_node_name(kind: i64); language; u16::try_from(kind).ok().and_then(|id| classic().grid_node_name(language, id)).unwrap_or_default());
text_call!(ffxu_place_name(index: i64); language; u16::try_from(index).ok().and_then(|id| classic().place_name(language, id)).unwrap_or_default());

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_save_picture(place: u32, x: f32, y: f32, z: f32, japanese: i32, out: *mut Buf) -> i32 {
    boundary(0, || unsafe {
        archive_bytes(out, classic().save_picture(place, [x, y, z], japanese != 0).unwrap_or_default())
    })
}
text_call!(ffxu_loc_text(index: i64); language; u32::try_from(index).ok().and_then(|id| classic().loc_text(language, id)).unwrap_or_default());
text_call!(ffxu_loc_text_utf8(index: i64); language; u32::try_from(index).ok().and_then(|id| classic().loc_text_utf8(language, id)).unwrap_or_default());
text_call!(ffxu_weapon_name(record: i64); language; {
    u32::try_from(record).ok().and_then(|rec| {
        let b = rec.to_le_bytes();
        classic().weapon_name(language, u16::from_le_bytes([b[0], b[1]]), b[2], b[3] & 1 != 0)
    }).unwrap_or_default()
});

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_weapon_model(_: *mut Game, record: i64) -> i32 {
    boundary(0, || {
        u32::try_from(record)
            .ok()
            .map_or(0, |rec| {
                let b = rec.to_le_bytes();
                i32::from(classic().weapon_model(u16::from_le_bytes([b[0], b[1]]), b[2]))
            })
    })
}

/// Lane B145: one motion clip of a character (`name` such as `c001`, `motion` its number such as
/// `0x109e`), the bytes [`ffx_import::chars::MotionClip::to_bytes`] gives; 0 and an empty buffer
/// when the archive is closed, the name unknown or the motion missing.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_motion_clip(name: *const c_char, motion: u32, out: *mut Buf) -> i32 {
    boundary(0, || unsafe {
        let Ok(name) = string(name) else { return archive_bytes(out, Vec::new()) };
        let bytes = u16::try_from(motion).ok().and_then(|m| classic().motion_clip(name, m)).unwrap_or_default();
        archive_bytes(out, bytes)
    })
}

/// Motion `motion` of character `owner` on the bones of `model`, which borrows its motions (`n175` stands in
/// `k004`'s `0x1001`): the bytes of [`ffxu_classic_motion_clip`], a pose for each bone of `model` in its own
/// order. 0 and an empty buffer also when `model` borrows nothing of `owner`'s.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_motion_clip_for(
    model: *const c_char,
    owner: *const c_char,
    motion: u32,
    out: *mut Buf,
) -> i32 {
    boundary(0, || unsafe {
        let (Ok(model), Ok(owner)) = (string(model), string(owner)) else { return archive_bytes(out, Vec::new()) };
        let clip = u16::try_from(motion).ok().and_then(|m| classic().motion_clip_for(model, owner, m));
        archive_bytes(out, clip.unwrap_or_default())
    })
}

/// Lane B252: model `name`'s battle idle motion number (`c001` gives `0x109e`, `s002` `0x1001`) from its
/// `.chr` ([`ffx_import::chars::battle_idle_in`]); -1 when the archive is closed, the name unknown, or the
/// model names no idle of its own.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_battle_idle(name: *const c_char) -> i32 {
    boundary(-1, || unsafe {
        let Ok(name) = string(name) else { return -1 };
        classic().battle_idle(name).map_or(-1, i32::from)
    })
}

/// Lane B252: model `name`'s base element per model (the element a rigid part's vertices are in:
/// `w002` gives 2, 3) from its `.chr` ([`ffx_import::chars::model_bases_in`]), the first `cap` of them
/// written to `out`. Returns how many the model has (more than `cap` when `out` is short); -1 when the
/// archive is closed, the name unknown or the table unreadable.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_model_bases(name: *const c_char, out: *mut u16, cap: i32) -> i32 {
    boundary(-1, || unsafe {
        let Ok(name) = string(name) else { return -1 };
        let bases = classic().model_bases(name);
        if bases.is_empty() {
            return -1;
        }
        if !out.is_null() {
            let n = bases.len().min(usize::try_from(cap).unwrap_or(0));
            std::ptr::copy_nonoverlapping(bases.as_ptr(), out, n);
        }
        i32::try_from(bases.len()).unwrap_or(i32::MAX)
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_has_x2_archive() -> i32 {
    boundary(0, || i32::from(classic().has_x2_archive()))
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_item_icon(_: *mut Game, id: i64) -> i32 {
    boundary(-1, || {
        u16::try_from(id)
            .ok()
            .and_then(|item| classic().item_icon(item))
            .map_or(-1, i32::from)
    })
}
text_call!(ffxu_classic_open_error(); ; OPEN_ERROR.with_borrow(Clone::clone));
text_call!(ffxu_classic_character_skeleton(); name; classic().character_skeleton(name).unwrap_or_default());
// lane B28: a model's attachment points (point 1: the head the game aims at, on its bone)
text_call!(ffxu_classic_character_points(); name; classic().character_points(name).unwrap_or_default());
// lane B208: a model's per-strand PS2 cloth parameters (gravity, damping, rod profile, anchors)
text_call!(ffxu_classic_cloth_params(); name; classic().character_cloth_params(name).unwrap_or_default());
text_call!(ffxu_classic_texture_uses(); level; classic().texture_uses(level).unwrap_or_default());
text_call!(ffxu_classic_map_game_data(); level; classic().map_game_data(level).unwrap_or_default());
// lane B64: every catalogue room's script exits in one pass ({"maps":{"70":[...],...}})
text_call!(ffxu_classic_all_map_exits(); ; classic().all_map_exits().unwrap_or_default());
text_call!(ffxu_classic_list(); needle; json!(classic().list(needle)).to_string());
text_call!(ffxu_classic_sounds(); kind, language; {
    Value::Array(classic().sounds(kind, language).into_iter().map(|s| json!({"id": s.id, "name": s.name, "bank": s.bank, "sample": s.sample})).collect()).to_string()
});

macro_rules! catalogue {
    ($symbol:ident, $method:ident) => {
        #[unsafe(no_mangle)]
        pub unsafe extern "C" fn $symbol(
            _: *mut Game,
            langs: *const *const c_char,
            count: u32,
            buf: *mut c_char,
            cap: u32,
        ) -> i32 {
            boundary(-1, || match unsafe { strings(langs, count) } {
                Ok(langs) => unsafe {
                    write_text(buf, cap, &classic().$method(&langs).unwrap_or_default())
                },
                Err(e) => unsafe { write_error(buf, cap, e) },
            })
        }
    };
}
catalogue!(ffxu_classic_map_catalogue, map_catalogue);
catalogue!(ffxu_classic_characters, character_list);

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_effect_switches(
    _: *mut Game,
    effect: *const c_char,
    names: *const *const c_char,
    count: u32,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    boundary(-1, || {
        match (unsafe { string(effect) }, unsafe { strings(names, count) }) {
            (Ok(effect), Ok(names)) => unsafe {
                write_json(buf, cap, &json!(classic().effect_switches(effect, &names)))
            },
            (Err(e), _) | (_, Err(e)) => unsafe { write_error(buf, cap, e) },
        }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_texture(
    _: *mut Game,
    path: *const c_char,
    face: i64,
    out: *mut Buf,
) -> i32 {
    boundary(0, || {
        let bytes = unsafe { string(path) }
            .ok()
            .zip(usize::try_from(face).ok())
            .and_then(|(p, f)| classic().texture_png(p, f))
            .unwrap_or_default();
        unsafe { archive_bytes(out, bytes) }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_runtime_texture(
    _: *mut Game,
    name: *const c_char,
    out: *mut Buf,
) -> i32 {
    boundary(0, || {
        let bytes = unsafe { string(name) }
            .ok()
            .and_then(|n| classic().runtime_texture_png(n))
            .unwrap_or_default();
        unsafe { archive_bytes(out, bytes) }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_texture_is_cube(_: *mut Game, path: *const c_char) -> i32 {
    boundary(0, || {
        i32::from(unsafe { string(path) }.is_ok_and(|p| classic().texture_is_cube(p)))
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_texture_request(
    _: *mut Game,
    id: i64,
    kind: *const c_char,
    name: *const c_char,
    face: i64,
) -> i32 {
    boundary(0, || {
        let result = unsafe { string(kind) }
            .ok()
            .zip(unsafe { string(name) }.ok())
            .and_then(|(k, n)| ask(k, n, face));
        i32::from(result.is_some_and(|a| classic().texture_request(id, a)))
    })
}

fn pixels_info(id: i64, p: Option<&ffx_import::Pixels>) -> Value {
    p.map_or_else(|| json!({"id": id, "found": false}), |p| json!({"id": id, "found": true, "width": p.width, "height": p.height, "faces": p.faces}))
}

// Byte storage for queued results is kept until the successful poll, then moved
// to the consumer-facing buffer by ffxu_texture_finished_pixels.
thread_local! {
    static FINISHED_PIXELS: RefCell<Vec<Option<Vec<u8>>>> = const { RefCell::new(Vec::new()) };
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_textures_finished(_: *mut Game, buf: *mut c_char, cap: u32) -> i32 {
    boundary(-1, || unsafe {
        pending_json("textures_finished", buf, cap, || {
            let mut payloads = Vec::new();
            let mut items = Vec::new();
            for (id, p) in classic().textures_finished() {
                let mut info = pixels_info(id, p.as_ref());
                if let Some(p) = p {
                    info["rgba_slot"] = json!(payloads.len());
                    payloads.push(Some(p.rgba));
                }
                items.push(info);
            }
            FINISHED_PIXELS.with_borrow_mut(|held| *held = payloads);
            Value::Array(items).to_string()
        })
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_texture_finished_pixels(
    _: *mut Game,
    slot: u32,
    out: *mut Buf,
) -> i32 {
    boundary(0, || {
        if out.is_null() {
            return 0;
        }
        let px = FINISHED_PIXELS
            .with_borrow_mut(|held| held.get_mut(slot as usize).and_then(Option::take));
        unsafe { archive_bytes(out, px.unwrap_or_default()) }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_texture_now(
    _: *mut Game,
    kind: *const c_char,
    name: *const c_char,
    face: i64,
    pixels: *mut Buf,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    boundary(-1, || {
        let px = unsafe { string(kind) }
            .ok()
            .zip(unsafe { string(name) }.ok())
            .and_then(|(k, n)| ask(k, n, face))
            .and_then(|a| classic().texture_rgba(&a));
        let text = pixels_info(0, px.as_ref()).to_string();
        unsafe {
            archive_bytes(pixels, px.map(|p| p.rgba).unwrap_or_default());
            write_text(buf, cap, &text)
        }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_dev_saves(_: *mut Game, out: *mut Buf) -> i32 {
    boundary(0, || {
        let bytes = classic()
            .dev_saves()
            .into_iter()
            .flat_map(|d| [d.number, d.map, d.entrance, d.scenario])
            .flat_map(|x| i32::from(x).to_le_bytes())
            .collect();
        unsafe { archive_bytes(out, bytes) }
    })
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_classic_sound_pcm(
    _: *mut Game,
    bank: *const c_char,
    sample: i64,
    pcm: *mut Buf,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    boundary(-1, || {
        let p = unsafe { string(bank) }
            .ok()
            .zip(u32::try_from(sample).ok())
            .and_then(|(bank, sample)| classic().sound_pcm(bank, sample));
        let (value, bytes) = p.map_or_else(|| (json!({"found": false}), Vec::new()), |p| {
            let (begin, end) = p.looped.map_or((-1, -1), |(a, b)| (i64::from(a), i64::from(b)));
            (json!({"found": true, "rate": p.rate, "channels": p.channels, "loop_begin": begin, "loop_end": end}), p.samples.into_iter().flat_map(i16::to_le_bytes).collect())
        });
        unsafe {
            archive_bytes(pcm, bytes);
            write_json(buf, cap, &value)
        }
    })
}

unsafe fn result_buf(out: *mut Buf, bytes: &[u8]) -> i32 {
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = Buf::from_slice(bytes);
    i32::from(!out.ptr.is_null())
}

fn hold_effect_draws(g: &mut Game, update: i64) {
    (g.fx, g.fx_topologies) = g
        .shared()
        .and_then(|s| {
            u32::try_from(update)
                .ok()
                .and_then(|u| s.vfx.frame(u))
                .or_else(|| s.vfx.latest())
        })
        .and_then(|f| crate::fxglow::encode_with_topology(&f))
        .unwrap_or_default();
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_effect_draws_held(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            hold_effect_draws(g, update);
            result_buf(out, &g.fx)
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_effect_draws_with_topology_held(
    g: *mut Game,
    update: i64,
    out: *mut Buf,
    topology: *mut Buf,
) -> i32 {
    unsafe {
        with_game(g, |g| {
            hold_effect_draws(g, update);
            result_buf(topology, &g.fx_topologies);
            result_buf(out, &g.fx)
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_effect_draws(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe { ffxu_effect_draws_held(g, update, out) }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_effect_draws_address(g: *mut Game, out: *mut Buf) -> i32 {
    unsafe { with_game(g, |g| result_buf(out, &g.fx)) }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_effect_draw_owners(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            g.held = u32::try_from(update)
                .ok()
                .and_then(crate::fxowner::owners)
                .map(|o| {
                    crate::fxowner::encode(&o)
                        .into_iter()
                        .flat_map(i32::to_le_bytes)
                        .collect()
                })
                .unwrap_or_default();
            result_buf(out, &g.held)
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_cloth_held(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            g.cloth = g
                .shared()
                .and_then(|s| u32::try_from(update).ok().and_then(|u| s.cloth.frame(u)))
                .map(|f| f.encode())
                .unwrap_or_default();
            result_buf(out, &g.cloth)
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_cloth_address(g: *mut Game, out: *mut Buf) -> i32 {
    unsafe { with_game(g, |g| result_buf(out, &g.cloth)) }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ptr::null_mut;

    #[test]
    fn json_drain_survives_probe_and_short_buffer() {
        let mut drain_count = 0;
        let mut drain = || {
            drain_count += 1;
            String::from("[1]")
        };
        let mut short = [0; 3];
        let mut full = [0; 4];
        unsafe {
            assert_eq!(pending_json("test", null_mut(), 0, &mut drain), 3);
            assert_eq!(pending_json("test", short.as_mut_ptr(), 3, &mut drain), 3);
            assert_eq!(pending_json("test", full.as_mut_ptr(), 4, &mut drain), 3);
            assert_eq!(std::ffi::CStr::from_ptr(full.as_ptr()).to_bytes(), b"[1]");
        }
        assert_eq!(drain_count, 1);
    }

    #[test]
    fn a_failed_open_says_why_without_a_handle() {
        let mut why = [0 as c_char; 256];
        let n = unsafe {
            assert_eq!(
                ffxu_classic_open(null_mut(), c"no-such-game-folder".as_ptr(), c"x".as_ptr()),
                0
            );
            ffxu_classic_open_error(null_mut(), why.as_mut_ptr(), 256)
        };
        assert!(n > 0);
        let text = unsafe { std::ffi::CStr::from_ptr(why.as_ptr()) };
        assert!(text.to_str().unwrap().starts_with("classic importer: "));
    }

    /// A kernel table of `size`-byte records `first..first + records.len()`, laid out as
    /// `Table::parse` reads it (one segment, its records back to back after the header).
    fn table(first: u16, size: usize, records: &[&[u8]]) -> ffx_kernel::Table {
        let mut bytes = Vec::new();
        bytes.extend(1u16.to_le_bytes());
        bytes.extend([0u8; 6]);
        bytes.extend(first.to_le_bytes());
        bytes.extend((first + records.len() as u16 - 1).to_le_bytes());
        bytes.extend(u16::try_from(size).unwrap().to_le_bytes());
        bytes.extend(u16::try_from(size * records.len()).unwrap().to_le_bytes());
        bytes.extend(20u32.to_le_bytes());
        for rec in records {
            bytes.extend(*rec);
        }
        ffx_kernel::Table::parse(&bytes).unwrap()
    }

    /// `w_name`-shaped records (72 bytes, as the game's): record `i`'s model column for
    /// character `k` (`+0x38 + 2 k`) is `models[i][k]`.
    fn w_name_table(first: u16, models: &[[u16; 7]]) -> ffx_kernel::Table {
        let records: Vec<[u8; 72]> = models
            .iter()
            .map(|column| {
                let mut rec = [0u8; 72];
                for (k, m) in column.iter().enumerate() {
                    rec[0x38 + 2 * k..0x3a + 2 * k].copy_from_slice(&m.to_le_bytes());
                }
                rec
            })
            .collect();
        table(first, 72, &records.iter().map(|r| r.as_slice()).collect::<Vec<_>>())
    }

    /// Lane B107 (review): a gear's 3D model is its `w_name` record's model column for its
    /// character; the record is the one the low 12 bits of the gear's name give, the first
    /// record for a name outside the table. None for an empty entry, a character who is not
    /// in the party, or a record too short for the column.
    #[test]
    fn weapon_models_come_from_the_name_records_model_column() {
        let names = w_name_table(
            3,
            &[
                [0x4001, 0x4002, 0, 0x4004, 0x4005, 0x4006, 0x4007],
                [0x4066, 0x4067, 0x4068, 0x4069, 0x406a, 0x406b, 0x406c],
                [0x4001; 7],
            ],
        );
        let model = |name: u16, k: u8| ffx_import::weapon_model_of(&names, name, k);
        assert_eq!(model(3, 0), Some(0x4001));
        assert_eq!(model(4, 6), Some(0x406c), "the column is the character's");
        assert_eq!(model(0x5003, 1), Some(0x4002), "the low 12 bits name the record");
        assert_eq!(model(3, 2), None, "an empty entry has no model");
        assert_eq!(model(3, 7), None, "not a party character");
        assert_eq!(model(2, 0), Some(0x4001), "a record before the table: the first");
        assert_eq!(model(6, 0), Some(0x4001), "a record past the table: the first");
        let short = table(0, 8, &[&[0u8; 8]]);
        assert_eq!(
            ffx_import::weapon_model_of(&short, 0, 0),
            None,
            "a record too short for the column"
        );
    }

    /// Lane B121: an item's 2D icon index is byte `+0x14` of its `item.bin`
    /// record (`id & 0x0fff`); `None` for missing or truncated records.
    #[test]
    fn item_icons_come_from_the_item_records_icon_byte() {
        let mut r0 = [0u8; 96];
        r0[0x14] = 22;
        let mut r1 = [0u8; 96];
        r1[0x14] = 34;
        let items = table(0, 96, &[&r0, &r1]);
        assert_eq!(ffx_import::item_icon_of(&items, 0x2000), Some(22));
        assert_eq!(ffx_import::item_icon_of(&items, 0x2001), Some(34));
        assert_eq!(ffx_import::item_icon_of(&items, 0x2002), None);
        let short = table(0, 16, &[&[0u8; 16]]);
        assert_eq!(ffx_import::item_icon_of(&short, 0x2000), None);
    }

    #[test]
    fn archive_abi_reads_besaid_and_tidus() {
        use std::ffi::CString;
        use std::time::{Duration, Instant};
        let Some(game) =
            crate::test_support::game_dir("abi::classic::archive_abi_reads_besaid_and_tidus")
        else {
            return;
        };
        let cache = Path::new(env!("CARGO_MANIFEST_DIR"))
            .parent()
            .unwrap()
            .parent()
            .unwrap()
            .join(".scratch")
            .join(format!("native-import-abi-{}", std::process::id()));
        let game_str = CString::new(game.as_os_str().as_encoded_bytes()).unwrap();
        let cache_str = CString::new(cache.as_os_str().as_encoded_bytes()).unwrap();
        // a cache inside the game folder is refused before anything is written
        let inside = game.join("ffxu-cache-refused");
        let inside_str = CString::new(inside.as_os_str().as_encoded_bytes()).unwrap();
        unsafe {
            assert_eq!(
                ffxu_classic_open(null_mut(), game_str.as_ptr(), inside_str.as_ptr()),
                0
            );
        }
        assert!(!inside.exists());
        let mut why = [0 as c_char; 512];
        let n = unsafe { ffxu_classic_open_error(null_mut(), why.as_mut_ptr(), 512) };
        assert!(n > 0);
        unsafe {
            assert_eq!(
                ffxu_classic_open(null_mut(), game_str.as_ptr(), cache_str.as_ptr()),
                1
            );
            assert_eq!(
                ffxu_classic_request(null_mut(), c"map".as_ptr(), c"bsil00".as_ptr()),
                1
            );
            assert_eq!(
                ffxu_classic_request(null_mut(), c"chr".as_ptr(), c"c001".as_ptr()),
                1
            );
        }
        fn read_json(f: impl Fn(*mut c_char, u32) -> i32) -> Value {
            let mut len = f(null_mut(), 0);
            loop {
                let cap = u32::try_from(len).unwrap() + 1;
                let mut bytes = vec![0; cap as usize];
                len = f(bytes.as_mut_ptr().cast(), cap);
                let n = usize::try_from(len).unwrap();
                if n < bytes.len() {
                    return serde_json::from_slice(&bytes[..n]).unwrap();
                }
            }
        }
        let deadline = Instant::now() + Duration::from_secs(90);
        let mut imported = 0;
        while imported != 2 && Instant::now() < deadline {
            for item in read_json(|b, cap| unsafe { ffxu_classic_finished(null_mut(), b, cap) })
                .as_array()
                .unwrap()
            {
                assert_eq!(item["error"], "");
                assert!(Path::new(item["path"].as_str().unwrap()).is_file());
                imported += 1;
            }
            std::thread::sleep(Duration::from_millis(15));
        }
        assert_eq!(imported, 2);
        let mut exits = json!({"ready":false});
        while exits["ready"] == false && Instant::now() < deadline {
            exits = read_json(|b, cap| unsafe { ffxu_map_exits(null_mut(), 0x46, b, cap) });
            std::thread::sleep(Duration::from_millis(15));
        }
        assert_eq!(exits["ready"], true);
        assert!(!exits["maps"].as_array().unwrap().is_empty());
        let catalogue = read_json(|b, cap| unsafe {
            ffxu_classic_map_catalogue(null_mut(), std::ptr::null(), 0, b, cap)
        });
        assert!(catalogue.to_string().contains("bsil00"));
        // lane B64/B66: batch map exits matches per-map exits for Besaid beach (0x46 = 70) and includes entrances
        let all_exits = read_json(|b, cap| unsafe { ffxu_classic_all_map_exits(null_mut(), b, cap) });
        let batch_besaid = all_exits["maps"]["70"]
            .as_array()
            .expect("batch exits for map 70");
        assert_eq!(batch_besaid, exits["maps"].as_array().unwrap());
        assert!(all_exits["maps"].as_object().unwrap().len() > 200);
        let besaid_entrances = all_exits["entrances"]["70"]
            .as_array()
            .expect("entrances for map 70");
        assert!(!besaid_entrances.is_empty(), "expected entrances targeting map 70");
        // lane B28: a fiend's head point (Dingo's point 1 hangs on its element 76, the head)
        let points = read_json(|b, cap| unsafe {
            ffxu_classic_character_points(null_mut(), c"m009".as_ptr(), b, cap)
        });
        let head = points
            .as_array()
            .unwrap()
            .iter()
            .find(|p| p["id"] == 1)
            .expect("point 1");
        assert_eq!(head["element"], 76);
        // lane B107 (review): a gear's 3D model through the ABI is its `w_name` record's model
        // column for its character (a straight read of the table), 0 for a character who is not
        // in the party or an empty entry
        let importer = ffx_import::Importer::open(Path::new(&game)).unwrap();
        let w_name = format!(
            "{}w_name.bin",
            ffx_text::Language::from_code("us").unwrap().kernel_dir()
        );
        let names = ffx_kernel::Table::parse(&importer.read(&w_name).unwrap()).unwrap();
        let record = |name: u16, k: u8| i64::from(name) | (i64::from(k) << 16);
        let mut records = 0;
        let mut per_character = [0usize; 7];
        for id in names.ids() {
            records += 1;
            let rec = names.record(id).unwrap();
            assert!(rec.len() >= 0x48, "w_name record {id} is {} bytes", rec.len());
            for k in 0..8u8 {
                let at = 0x38 + 2 * usize::from(k);
                let straight = u16::from_le_bytes([rec[at], rec[at + 1]]);
                let got = unsafe { ffxu_weapon_model(null_mut(), record(id, k)) };
                if k == 7 {
                    assert_eq!(got, 0, "character {k} is not in the party");
                    continue;
                }
                assert_eq!(got, i32::from(straight), "record {id}, character {k}");
                assert_eq!(
                    unsafe { ffxu_weapon_model(null_mut(), record(0x5000 | id, k)) },
                    got,
                    "the low 12 bits name the record"
                );
                if straight != 0 {
                    assert_eq!(straight & 0xf000, 0x4000, "record {id}, character {k}");
                    per_character[usize::from(k)] += 1;
                }
            }
        }
        // Brotherhood is gear name 0x5001: record 1, Tidus's first sword (w001)
        assert_eq!(
            unsafe { ffxu_weapon_model(null_mut(), record(0x5001, 0)) },
            0x4001
        );
        eprintln!("w_name: {records} records; a model for {per_character:?} entries per character");
        assert!(
            records > 100 && per_character.iter().all(|&n| n > 0),
            "{records} records, models per character {per_character:?}"
        );

        // Lane B121: item icons from item.bin (+0x14) and the 0x3dc0 HD icon sheet.
        let item_bytes = importer
            .read("ffx_ps2/ffx/master/new_uspc/battle/kernel/item.bin")
            .unwrap();
        let items = ffx_kernel::Table::parse(&item_bytes).unwrap();
        let mut item_count = 0;
        for id in items.ids() {
            item_count += 1;
            let rec = items.record(id).unwrap();
            assert!(rec.len() > 0x14, "item record {id} is {} bytes", rec.len());
            let got = unsafe { ffxu_item_icon(null_mut(), i64::from(0x2000 | id)) };
            assert_eq!(got, i32::from(rec[0x14]), "item {id}");
        }
        assert!(item_count >= 100, "only {item_count} item records");
        assert_eq!(unsafe { ffxu_item_icon(null_mut(), 0x3000) }, -1, "non-item id");
        assert_eq!(unsafe { ffxu_item_icon(null_mut(), -1) }, -1, "negative id");
        assert_eq!(unsafe { ffxu_item_icon(null_mut(), 0x2fff) }, -1, "out-of-range item id");
        // Lane B151: item help and key item (0xa000, important.bin) name & help.
        let mut hbuf = [0 as c_char; 512];
        let lang_us = c"us".as_ptr();
        let hlen = unsafe { ffxu_kernel_help(null_mut(), 0x2000, lang_us, hbuf.as_mut_ptr(), hbuf.len() as u32) };
        assert!(hlen > 0, "Potion kernel help empty");
        let klen = unsafe { ffxu_kernel_name(null_mut(), 0xa000, lang_us, hbuf.as_mut_ptr(), hbuf.len() as u32) };
        assert!(klen > 0, "Key item 0xa000 name empty");
        let khlen = unsafe { ffxu_kernel_help(null_mut(), 0xa000, lang_us, hbuf.as_mut_ptr(), hbuf.len() as u32) };
        assert!(khlen > 0, "Key item 0xa000 help empty");
        // Lane B424: ffxu_decode_text uses display quote rule (0x0c opens by context; explicit 0x65 stays U+201D).
        let quote_bytes: &[u8] = &[0x68, 0x84, 0x7d, 0x70, 0x3a, 0x3c, 0x68, 0x84, 0x7d, 0x78, 0x74, 0x3c];
        let qlen = unsafe {
            ffxu_decode_text(null_mut(), quote_bytes.as_ptr(), quote_bytes.len() as u32, lang_us, hbuf.as_mut_ptr(), hbuf.len() as u32)
        };
        assert!(qlen > 0, "ffxu_decode_text returned {qlen}");
        let qdecoded = unsafe { std::ffi::CStr::from_ptr(hbuf.as_ptr()) }.to_str().unwrap();
        assert_eq!(qdecoded, "Yuna \u{201c}Yunie\u{201d}", "ffxu_decode_text must turn opening 0x0c quotes into U+201C");
        let curly_bytes: &[u8] = &[0x30 + 0x65, 0x3a, 0x30 + 0x64];
        let clen = unsafe {
            ffxu_decode_text(null_mut(), curly_bytes.as_ptr(), curly_bytes.len() as u32, lang_us, hbuf.as_mut_ptr(), hbuf.len() as u32)
        };
        assert!(clen > 0, "ffxu_decode_text returned {clen}");
        let cdecoded = unsafe { std::ffi::CStr::from_ptr(hbuf.as_ptr()) }.to_str().unwrap();
        assert_eq!(cdecoded, "\u{201d} \u{201c}", "explicit curly closing slot 0x65 must remain U+201D");
        let sheet = importer
            .runtime_texture_rgba("ffx_data/gamedata/ps3data/menu_us/d3d11/icon.dds.phyre")
            .expect("menu_us/d3d11/icon.dds.phyre decodes");
        assert!(sheet.width >= 256 && sheet.height >= 128, "icon sheet {}x{}", sheet.width, sheet.height);
        assert_eq!(sheet.rgba.len(), (sheet.width * sheet.height * 4) as usize);

        // Lane B145: reserve battle idle clips through the C ABI for c001..c008 (plus missing/invalid inputs).
        for (name, motion) in [
            (c"c001", 0x109eu32),
            (c"c002", 0x1047),
            (c"c003", 0x1000),
            (c"c004", 0x1006),
            (c"c005", 0x1011),
            (c"c006", 0x1003),
            (c"c007", 0x1000),
            (c"c008", 0x1000),
        ] {
            let mut buf = Buf::default();
            let ok = unsafe { ffxu_classic_motion_clip(name.as_ptr(), motion, &raw mut buf) };
            assert_eq!(ok, 1, "{name:?} {motion:#x}");
            assert!(buf.len > 12 && !buf.ptr.is_null());
            let raw = unsafe { std::slice::from_raw_parts(buf.ptr, buf.len as usize) };
            let frames = u32::from_le_bytes(raw[0..4].try_into().unwrap()) as usize;
            let bones = u32::from_le_bytes(raw[4..8].try_into().unwrap()) as usize;
            let fps = f32::from_le_bytes(raw[8..12].try_into().unwrap());
            assert!(frames > 4 && bones > 30 && (fps - 30.0).abs() < 1.0);
            assert_eq!(raw.len(), 12 + frames * bones * 10 * 4);
        }
        // a shared skeleton's motion on a model that borrows it: Botta's 70 bones in k004's stand, which has 68
        let bones_of = |model: &std::ffi::CStr, owner: &std::ffi::CStr, motion| {
            let mut buf = Buf::default();
            let ok = unsafe { ffxu_classic_motion_clip_for(model.as_ptr(), owner.as_ptr(), motion, &raw mut buf) };
            assert_eq!(ok, i32::from(buf.len > 0), "{model:?} {owner:?} {motion:#x}");
            (ok == 1).then(|| unsafe { std::slice::from_raw_parts(buf.ptr, buf.len as usize) }[4..8].to_vec())
        };
        assert_eq!(bones_of(c"n175", c"k004", 0x1001), Some(70u32.to_le_bytes().to_vec()));
        assert_eq!(bones_of(c"n175", c"k505", 0x1004), None);
        assert_eq!(bones_of(c"n175", c"k004", 0x1_1001), None);
        // Lane B252: every party model's battle idle read from its .chr is the one B145 found live
        for (name, motion) in [
            (c"c001", 0x109e),
            (c"c002", 0x1047),
            (c"c003", 0x1000),
            (c"c004", 0x1006),
            (c"c005", 0x1011),
            (c"c006", 0x1003),
            (c"c007", 0x1000),
            (c"c008", 0x1000),
            (c"s001", 0x1000),
            (c"s002", 0x1001),
            (c"s003", 0x1001),
            (c"s004", 0x1001),
        ] {
            assert_eq!(unsafe { ffxu_classic_battle_idle(name.as_ptr()) }, motion, "{name:?}");
        }
        assert_eq!(unsafe { ffxu_classic_battle_idle(c"x001".as_ptr()) }, -1);
        // Lane B252: a rigid weapon's parts sit on the elements the game bound them to (B252's live dump)
        for (name, want) in [(c"w002", &[2u16, 3][..]), (c"w045", &[3, 4]), (c"w098", &[4, 7, 10, 13, 16, 17]), (c"w068", &[1])] {
            let mut got = [0u16; 8];
            let n = unsafe { ffxu_classic_model_bases(name.as_ptr(), got.as_mut_ptr(), 8) };
            assert_eq!(&got[..usize::try_from(n).unwrap()], want, "{name:?}");
        }
        let mut one = [0u16; 1];
        assert_eq!(unsafe { ffxu_classic_model_bases(c"w098".as_ptr(), one.as_mut_ptr(), 1) }, 6);
        assert_eq!(one[0], 4);
        assert_eq!(unsafe { ffxu_classic_model_bases(c"w098".as_ptr(), std::ptr::null_mut(), 0) }, 6);
        let mut empty = Buf::default();
        assert_eq!(unsafe { ffxu_classic_motion_clip(c"c001".as_ptr(), 0x0fff, &raw mut empty) }, 0);
        assert_eq!(empty.len, 0);
        assert_eq!(unsafe { ffxu_classic_motion_clip(c"c001".as_ptr(), 0x1_0000, &raw mut empty) }, 0);
        assert_eq!(unsafe { ffxu_classic_motion_clip(c"x001".as_ptr(), 0x1000, &raw mut empty) }, 0);
        std::fs::remove_dir_all(cache).unwrap();
    }

    #[test]
    fn character_points_are_a_json_list_or_nothing() {
        // without the archive an empty text; with it (another test may have opened it) a list; never an error
        let mut buf = [1 as c_char; 8];
        let n = unsafe {
            ffxu_classic_character_points(null_mut(), c"no-such-model".as_ptr(), buf.as_mut_ptr(), 8)
        };
        let text = unsafe { std::ffi::CStr::from_ptr(buf.as_ptr()) }.to_str().unwrap();
        assert!(n == 0 && text.is_empty() || n == 2 && text == "[]", "{n} {text}");
    }

    #[test]
    fn all_map_exits_is_json_or_nothing() {
        // without the archive an empty text; with it a JSON object starting with '{'; never an error
        let mut buf = [1 as c_char; 16];
        let n = unsafe { ffxu_classic_all_map_exits(null_mut(), buf.as_mut_ptr(), 16) };
        assert!(n >= 0, "unexpected error return: {n}");
        if n > 0 {
            let text = unsafe { std::ffi::CStr::from_ptr(buf.as_ptr()) }.to_str().unwrap();
            assert!(text.starts_with('{'), "unexpected payload prefix: {text}");
        }
    }

    #[test]
    fn motion_clip_handles_bad_arguments_without_panicking() {
        let mut buf = Buf::default();
        unsafe {
            assert_eq!(ffxu_classic_motion_clip(std::ptr::null(), 0x1000, &raw mut buf), 0);
            assert_eq!(buf.len, 0);
            assert_eq!(ffxu_classic_motion_clip(c"c001".as_ptr(), 0x1000, null_mut()), 0);
            assert_eq!(ffxu_classic_motion_clip(c"c001".as_ptr(), u32::MAX, &raw mut buf), 0);
            assert_eq!(ffxu_classic_motion_clip(c"".as_ptr(), 0x1000, &raw mut buf), 0);
            assert_eq!(ffxu_classic_motion_clip(c"no-such-model".as_ptr(), 0x1000, &raw mut buf), 0);
            assert_eq!(ffxu_classic_motion_clip_for(std::ptr::null(), c"k004".as_ptr(), 0x1001, &raw mut buf), 0);
            assert_eq!(ffxu_classic_motion_clip_for(c"n175".as_ptr(), std::ptr::null(), 0x1001, &raw mut buf), 0);
            assert_eq!(buf.len, 0);
            assert_eq!(ffxu_classic_motion_clip_for(c"n175".as_ptr(), c"k004".as_ptr(), 0x1001, null_mut()), 0);
            assert_eq!(ffxu_classic_motion_clip_for(c"n175".as_ptr(), c"k004".as_ptr(), u32::MAX, &raw mut buf), 0);
            assert_eq!(ffxu_classic_motion_clip_for(c"".as_ptr(), c"".as_ptr(), 0x1001, &raw mut buf), 0);
            assert_eq!(ffxu_classic_battle_idle(std::ptr::null()), -1);
            assert_eq!(ffxu_classic_battle_idle(c"".as_ptr()), -1);
            assert_eq!(ffxu_classic_battle_idle(c"no-such-model".as_ptr()), -1);
            assert_eq!(ffxu_classic_model_bases(std::ptr::null(), std::ptr::null_mut(), 0), -1);
            assert_eq!(ffxu_classic_model_bases(c"no-such-model".as_ptr(), std::ptr::null_mut(), 0), -1);
        }
    }

    #[test]
    fn decode_text_turns_opening_double_quotes_by_context() {
        let Some(game) = crate::test_support::game_dir("abi::classic::decode_text_turns_opening_double_quotes_by_context") else {
            return;
        };
        // Use a local Classic instance so this test never races with archive_abi_reads_besaid_and_tidus
        // on the process-global classic() singleton.
        let cache = std::env::temp_dir().join(format!("ffxu-quote-test-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&cache);
        std::fs::create_dir_all(&cache).unwrap();
        let local = crate::classic::Classic::default();
        local.open(&game, cache.clone()).expect("open classic archive");

        // Western game bytes for: Yuna "Yunie"
        // Table slots: Y=0x38(0x68), u=0x54(0x84), n=0x4d(0x7d), a=0x40(0x70), space=0x0a(0x3a),
        // straight quote=0x0c(0x3c), i=0x48(0x78), e=0x44(0x74)
        let bytes: &[u8] = &[0x68, 0x84, 0x7d, 0x70, 0x3a, 0x3c, 0x68, 0x84, 0x7d, 0x78, 0x74, 0x3c];
        assert_eq!(
            local.decode_for_display("us", bytes).as_deref(),
            Some("Yuna \u{201c}Yunie\u{201d}"),
            "Classic::decode_for_display must turn opening straight quotes (0x0c) into U+201C"
        );

        // Explicit curly slots (0x65 = U+201D, 0x64 = U+201C) are preserved verbatim by display decoding.
        let explicit_curly: &[u8] = &[0x30 + 0x65, 0x3a, 0x30 + 0x64];
        assert_eq!(
            local.decode_for_display("us", explicit_curly).as_deref(),
            Some("\u{201d} \u{201c}"),
            "explicit curly closing quote slot 0x65 must remain U+201D"
        );

        // Lossless Classic::decode stays unchanged for editors / round-trips.
        assert_eq!(
            local.decode("us", bytes).as_deref(),
            Some("Yuna \u{201d}Yunie\u{201d}"),
            "lossless Classic::decode must keep raw table glyph U+201D for slot 0x0c"
        );
        let _ = std::fs::remove_dir_all(&cache);
    }
}
