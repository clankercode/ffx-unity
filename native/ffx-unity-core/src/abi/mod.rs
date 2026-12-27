//! C boundary helpers. These never dereference an audio-thread handle.
mod ap_share; // optional full-party AP share at battle end
mod arena; // lane B289 (arena-ui)
mod arena_help; // lane B506 (arena-helper): the keeper screens' area names
mod atel; // lane B68 (atel-view)
mod battle;
mod battle_cameras; // lane B52 (battle-cameras)
mod battle_sync; // lane B603 (mp-battle-tap)
mod cheats; // lane B290 (mod-actions): grant AP for mods and menus
mod save_editor; // lane B416 (save-editor-1): live save-block editor ABI
mod soundtrack; // lane B517 (soundtrack-toggle): Arranged/Original soundtrack switch ABI
mod ability_curator; // lane B431 (ability-unlearn): Ability Curator ABI
mod classic;
mod cloister; // lane B33 (cloister-skip)
mod completion; // lane B400 (completionist): ffxu_completion_read / ffxu_completion_navmap (+ _list, B463b)
mod core;
mod dream; // lane B23 (screen-passes)
mod editors; // lane B138 (kernel-text-editor)
mod encounters; // lane B614 (mp-encounters)
mod enemy_editor; // lane B134 (enemy-editor)
mod mods; // lane B134 (enemy-editor)
mod shatter; // lane B23 (screen-passes)
mod entry; // lane B512 (battle-entry-effect)
pub(crate) mod diagnostics;
pub(crate) use classic::boundary;
#[cfg(test)]
pub(crate) use core::ffxu_stop;
#[cfg(test)]
pub(crate) use fx::{
    ffxu_fx_draw_owners as fx_draw_owners, ffxu_fx_events as fx_events, ffxu_fx_hooks as fx_hooks,
    ffxu_fx_owned_update as fx_owned_update,
};
mod abilities; // lane B152 (abilities-page)
mod extra_menus; // lane B196 (aeon-tutorial)
mod flash;
mod blitz; // lane B154 (blitz-ui)
mod formation; // lane B117 (formation)
mod equipment; // lane B153 (equipment-page)
mod equipment_table; // lane B449 (auto-sale-marks)
mod party_picker; // lane B150 (party-picker)
mod heading; // lane B39 (first-person-turn)
mod items; // lane B151 (items-page)
mod jecht_spheres; // lane B436 (jecht-sphere-map): the spheres placed in a room, the save's bits
mod forced_paths; // lane B579 (sin-forced-paths): the event lines that force the player's direction
mod status_overdrive; // lane B162 (status-page)
mod fx;
mod import_recent; // lane B8 (loading screens)
pub(crate) mod map; // lane B12 (map)
mod media;
mod minigame; // lane B163 (small-fixes)
mod mix; // lane B421 (mix-tracker)
pub(crate) mod pause; // lane B418 (pause-menu-polish)
mod lightning; // lane B248 (thunder-plains)
mod player_gait; // lane B599 (mp-field-read)
mod scene_actors; // lane mp-scene-actors: field characters lent to a mod, the leader hidden
mod magic_urn; // lane B516 (magic-urn-helper): the live pick of the Magic Urn battles
mod ronso; // lane B270 (ronso-hint)
mod capture; // lane B291 (capture-helper)
mod overdrive; // lane B28 (battle-polish)
mod overdrive_sync; // lane mp-overdrive (API 64)
mod parts; // lane B22 (baaj-models)
mod sensor; // lane B48 (sensor)
mod shop; // lane B102 (shop)
pub(crate) mod message_text;
mod msg_skip; // lane B98 (msg-skip)
mod cursor_sound; // lane B476 (menu-cursor-sound)
mod game_menu; // lane menu-instant-select: the game menu that is up, its cursor put on a row
pub(crate) mod name_entry;
pub(crate) mod pickups; // lane B16 (pickup-toasts)
pub(crate) mod saves;
mod setup;
mod sphere_grid; // lane B32 (sphere-grid)
mod talk; // lane B70 (click-to-move)
mod layer_state; // lane B164 (water-edges)
mod texanim; // lane B19 (room-animations)
mod vfx_actors; // lane B181 (battle-visuals-2)
mod mesh_matrices; // lane B419 (mimic-look)
mod actor_hsv; // lane B193 (petrify-look)

use std::ffi::{CStr, c_char};
use std::sync::atomic::{AtomicBool, Ordering};
use std::{
    panic::{AssertUnwindSafe, catch_unwind},
    ptr,
};

use crate::game::Game;

static NATIVE_OPENING: AtomicBool = AtomicBool::new(false);

pub(crate) fn native_opening() -> bool {
    NATIVE_OPENING.load(Ordering::Relaxed)
}
#[allow(dead_code)] // Used by the Flash ABI.
pub(crate) fn set_native_opening(on: bool) {
    NATIVE_OPENING.store(on, Ordering::Relaxed);
}

#[repr(C)]
#[derive(Clone, Copy, Default)]
pub struct Buf {
    pub ptr: *const u8,
    pub len: u32,
}

impl Buf {
    pub fn from_slice(s: &[u8]) -> Self {
        if s.is_empty() {
            return Self::default();
        }
        u32::try_from(s.len()).map_or_else(
            |_| Self::default(),
            |len| Self {
                ptr: s.as_ptr(),
                len,
            },
        )
    }
}

pub(crate) unsafe fn with_game<R: Default>(g: *mut Game, f: impl FnOnce(&mut Game) -> R) -> R {
    // SAFETY: Unity supplies a live main-thread-owned handle; null is accepted.
    let Some(g) = (unsafe { g.as_mut() }) else {
        return R::default();
    };
    catch_unwind(AssertUnwindSafe(|| f(g))).unwrap_or_else(|_| {
        g.error = "panic in native plugin".into();
        R::default()
    })
}

pub(crate) unsafe fn string<'a>(s: *const c_char) -> Result<&'a str, &'static str> {
    if s.is_null() {
        return Err("missing UTF-8 string");
    }
    // SAFETY: the caller supplies a readable NUL-terminated C string.
    unsafe { CStr::from_ptr(s) }
        .to_str()
        .map_err(|_| "invalid UTF-8 string")
}

pub(crate) unsafe fn write_text(buf: *mut c_char, cap: u32, text: &str) -> i32 {
    let Ok(len) = i32::try_from(text.len()) else {
        return -1;
    };
    if !buf.is_null() && (cap as usize) > text.len() {
        // SAFETY: the caller supplies a writable buffer of cap bytes.
        unsafe {
            ptr::copy_nonoverlapping(text.as_ptr(), buf.cast::<u8>(), text.len());
            *buf.add(text.len()) = 0;
        }
    }
    len
}

pub(crate) unsafe fn write_error(buf: *mut c_char, cap: u32, message: &str) -> i32 {
    if !buf.is_null() && cap > 0 {
        // Clear any stale text when the error does not fit.
        unsafe {
            *buf = 0;
        }
    }
    unsafe { write_text(buf, cap, message) };
    -1
}

pub(crate) unsafe fn write_json(buf: *mut c_char, cap: u32, value: &serde_json::Value) -> i32 {
    unsafe { write_text(buf, cap, &value.to_string()) }
}

#[cfg(test)]
mod tests {
    /// A panic that leaves an `extern "C"` function ends the player, so an export that builds text or opens files runs
    /// under a guard. The bare ones left are switches and counters.
    #[test]
    fn an_export_that_builds_text_has_a_panic_guard() {
        const GUARDS: [&str; 6] =
            ["with_game(", " boundary(", "::boundary(", "catch_unwind(", "run_json(", "warp_answer("];
        const BUILDS: [&str; 6] = ["format!", "println!", "json!", "write_text(", "write_json(", "Path::"];
        let has = |body: &str, words: &[&str]| words.iter().any(|w| body.contains(w));
        let (mut marked, mut exports, mut bare) = (0, 0, Vec::new());
        let mut paths = vec![std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("src")];
        while let Some(path) = paths.pop() {
            if path.is_dir() {
                paths.extend(std::fs::read_dir(&path).unwrap().map(|e| e.unwrap().path()));
                continue;
            }
            let text = std::fs::read_to_string(&path).unwrap();
            marked += text.matches("(no_mangle)]\n").count();
            for item in text.split("extern \"C\" fn ").skip(1) {
                let (name, rest) = item.split_once('(').unwrap();
                // a macro's exports are named by its parameter ("$symbol")
                if !name.starts_with("ffxu_") && !name.starts_with('$') {
                    continue;
                }
                exports += 1;
                let body = rest.split("\n}").next().unwrap();
                if has(body, &BUILDS) && !has(body, &GUARDS) {
                    bare.push(name.to_owned());
                }
            }
        }
        assert!(exports > 300, "{exports}");
        assert_eq!(exports, marked, "exports this test does not read");
        bare.sort();
        assert!(bare.is_empty(), "exports without a panic guard: {bare:?}");
    }
}
