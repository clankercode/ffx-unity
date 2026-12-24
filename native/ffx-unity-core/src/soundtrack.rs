// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B517, soundtrack-toggle): Arranged/Original soundtrack switch on the game thread.

//! The soundtrack row's rule: write the exact save byte at `g_SaveData + 0x5ec` and call the game's own
//! refresh (`iMusicRefreshBgmType`, 0x008c_c170) once, at a frame boundary. That is the game's config menu's
//! path (`MenuConfig_SetBgmType`, `0x008c_b0b0`): the byte becomes `0` (arranged) or `1` (original), and the
//! refresh passes bit 0 to `iMuiscSetBgmType`, which stops the music now playing and restarts it on the other
//! bank (`FfxFmod_musicSwitchBGM`, command `0x2e`). So the track keeps its place only as far as the game's own
//! switch does: it restarts.

use ffx_bridge::Mem as _;
use serde_json::{Value, json};

use crate::battle::Source;

/// `g_SaveData` base (`MsGetSaveEventAddress`, `0x00785240`).
pub const SAVE_DATA_BASE: u32 = 0x0112_ca90;
/// `g_SaveData + 0x5ec` `soundtrack_type` (0 arranged, 1 original).
pub const SOUNDTRACK_OFFSET: u32 = 0x5ec;
pub const SAVE_SOUNDTRACK_TYPE: u32 = SAVE_DATA_BASE + SOUNDTRACK_OFFSET;

/// Gate addresses.
pub const CURRENT_MAP: u32 = 0x012f_bc40;
pub const TITLE_MAP: u32 = 0x17;
pub const OPENING_MAP: u32 = 0x15c;
pub const ATTRACT_MAP: u32 = 0x15d;
/// `G_PHYRE_APPLICATION` (`g_app`): pointer to the application; byte `+0x3a0` is the loading screen flag
/// (`graphicIsLoadingScreenActive_00641c40`).
pub const G_PHYRE_APPLICATION: u32 = 0x00cc_9cd8;
pub const APP_LOADING_SCREEN: u32 = 0x3a0;
/// `g_FMVPlayerManager`: pointer to the movie player; byte `+0x6d0` is nonzero while a movie is playing.
pub const FMV_MANAGER: u32 = 0x00cd_ed3c;
pub const FMV_PLAYING: u32 = 0x6d0;

/// `iMusicRefreshBgmType` (`0x008c_c170`): passes bit 0 of the save byte to `iMuiscSetBgmType`.
pub const I_MUSIC_REFRESH_BGM_TYPE: u32 = 0x008c_c170;

pub trait SoundtrackBackend {
    fn write_byte(&mut self, addr: u32, val: u8);
    fn refresh_bgm_type(&mut self) -> Result<u32, String>;
}

fn read_u8(src: &impl Source, addr: u32) -> Option<u8> {
    let mut b = [0u8; 1];
    src.read(addr, &mut b).then_some(b[0])
}

fn read_u32(src: &impl Source, addr: u32) -> Option<u32> {
    let mut b = [0u8; 4];
    src.read(addr, &mut b).then(|| u32::from_le_bytes(b))
}

/// Whether the game's loading screen is active (`graphicIsLoadingScreenActive_00641c40`).
fn loading(src: &impl Source) -> bool {
    read_u32(src, G_PHYRE_APPLICATION)
        .filter(|p| *p != 0)
        .and_then(|p| read_u8(src, p + APP_LOADING_SCREEN))
        .is_some_and(|v| v != 0)
}

/// Whether a movie is playing (`g_FMVPlayerManager + 0x6d0`).
fn movie_playing(src: &impl Source) -> bool {
    read_u32(src, FMV_MANAGER)
        .filter(|p| *p != 0)
        .and_then(|p| read_u8(src, p + FMV_PLAYING))
        .is_some_and(|v| v != 0)
}

/// Why the switch cannot run now, or `None`.
///
/// Refuses: not running, no game loaded (map 0, opening, attract), the title screen, a borrowed save block (the
/// switch is a byte of it), the loading screen, a movie.
/// Battle, menus (Esc) and pause all allow it: the game's own switch works there.
pub fn gate(src: &impl Source) -> Option<&'static str> {
    let Some(map) = read_u32(src, CURRENT_MAP) else {
        return Some("the game is not running");
    };
    if map == TITLE_MAP {
        return Some("the title screen is showing");
    }
    if map == 0 || map == OPENING_MAP || map == ATTRACT_MAP {
        return Some("no game is loaded");
    }
    if crate::save_borrow::borrowed() {
        return Some(crate::save_borrow::NOT_WHILE_BORROWED);
    }
    if loading(src) {
        return Some("a loading screen is showing");
    }
    if movie_playing(src) {
        return Some("a movie is playing");
    }
    None
}

/// The save byte's current soundtrack type (0 arranged, 1 original), if readable.
pub fn read_value(src: &impl Source) -> Option<u8> {
    read_u8(src, SAVE_SOUNDTRACK_TYPE)
}

/// State JSON for the row: value (0 arranged, 1 original), available, reason (null when available).
pub fn state(src: &impl Source) -> Value {
    let value = u32::from(read_value(src).unwrap_or(0));
    match gate(src) {
        None => json!({ "value": value, "available": true, "reason": null }),
        Some(why) => json!({ "value": value, "available": false, "reason": why }),
    }
}

/// Writes the exact byte (`0` arranged, `1` original) and calls the refresh once, in that order.
pub fn apply(backend: &mut impl SoundtrackBackend, original: bool) -> Result<Value, String> {
    let want: u8 = u8::from(original);
    backend.write_byte(SAVE_SOUNDTRACK_TYPE, want);
    backend
        .refresh_bgm_type()
        .map_err(|e| format!("iMusicRefreshBgmType failed: {e}"))?;
    Ok(json!({ "ok": true, "save_byte": want }))
}

/// [`gate`] then [`apply`]: a refused switch writes nothing and calls nothing.
#[cfg(test)]
pub fn apply_checked(
    src: &impl Source,
    backend: &mut impl SoundtrackBackend,
    original: bool,
) -> Result<Value, String> {
    if let Some(why) = gate(src) {
        return Err(why.to_string());
    }
    apply(backend, original)
}

pub struct ExecSoundtrack<'a>(pub &'a mut ffx_host::exec::Exec);

impl SoundtrackBackend for ExecSoundtrack<'_> {
    fn write_byte(&mut self, addr: u32, val: u8) {
        self.0.mem().write(addr, val);
    }
    fn refresh_bgm_type(&mut self) -> Result<u32, String> {
        self.0
            .call_cdecl(I_MUSIC_REFRESH_BGM_TYPE, &[])
            .map_err(|e| e.to_string())
    }
}

/// Runs one queued switch on the game thread at a frame boundary: re-checks [`gate`], applies, logs one line,
/// and returns the JSON result string.
pub(crate) fn run(exec: &mut ffx_host::exec::Exec, original: bool) -> String {
    if let Some(why) = gate(exec.arena()) {
        return json!({ "ok": false, "save_byte": -1, "error": why }).to_string();
    }
    let mut backend = ExecSoundtrack(exec);
    match apply(&mut backend, original) {
        Ok(v) => {
            eprintln!("ffx soundtrack: applied original={original}: {v}");
            v.to_string()
        }
        Err(e) => {
            eprintln!("ffx soundtrack: refused original={original}: {e}");
            json!({ "ok": false, "save_byte": -1, "error": e }).to_string()
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::HashMap;

    struct MapSource(HashMap<u32, u8>);
    impl MapSource {
        fn field() -> Self {
            let mut m = Self(HashMap::new());
            m.u32(CURRENT_MAP, 70);
            m
        }
        fn u8(&mut self, a: u32, v: u8) { self.0.insert(a, v); }
        fn u32(&mut self, a: u32, v: u32) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() { self.0.insert(a + i as u32, b); }
        }
    }
    impl Source for MapSource {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            for (i, slot) in out.iter_mut().enumerate() {
                let Some(&b) = self.0.get(&(addr + i as u32)) else { return false; };
                *slot = b;
            }
            true
        }
    }

    struct FakeBackend {
        bytes: HashMap<u32, u8>,
        writes: Vec<(u32, u8)>,
        refresh_calls: u32,
        seen_before_refresh: Vec<u8>,
        fail_refresh: bool,
    }
    impl FakeBackend {
        fn new(byte: u8) -> Self {
            let mut bytes = HashMap::new();
            bytes.insert(SAVE_SOUNDTRACK_TYPE, byte);
            Self { bytes, writes: Vec::new(), refresh_calls: 0, seen_before_refresh: Vec::new(), fail_refresh: false }
        }
    }
    impl SoundtrackBackend for FakeBackend {
        fn write_byte(&mut self, addr: u32, val: u8) {
            self.writes.push((addr, val));
            self.bytes.insert(addr, val);
        }
        fn refresh_bgm_type(&mut self) -> Result<u32, String> {
            self.refresh_calls += 1;
            self.seen_before_refresh.push(*self.bytes.get(&SAVE_SOUNDTRACK_TYPE).unwrap_or(&0));
            if self.fail_refresh { return Err("call failed".into()); }
            Ok(1)
        }
    }

    #[test]
    fn apply_writes_exact_save_byte_and_calls_refresh_once() {
        for (start, original, want) in [(0xaa, false, 0), (0x3f, true, 1), (1, false, 0), (0, true, 1)] {
            let mut backend = FakeBackend::new(start);
            let out = apply(&mut backend, original).expect("apply");
            assert_eq!(backend.bytes[&SAVE_SOUNDTRACK_TYPE], want, "exact byte for original={original} from {start:#x}");
            assert_eq!(backend.writes, vec![(SAVE_SOUNDTRACK_TYPE, want)], "one exact write");
            assert_eq!(backend.refresh_calls, 1, "one refresh call");
            assert_eq!(backend.seen_before_refresh, vec![want], "refresh reads the new byte");
            assert_eq!(out["ok"], true);
            assert_eq!(out["save_byte"], want);
        }
    }

    #[test]
    fn apply_reports_a_failed_refresh() {
        let mut backend = FakeBackend::new(0);
        backend.fail_refresh = true;
        let err = apply(&mut backend, true).unwrap_err();
        assert!(err.contains("iMusicRefreshBgmType failed"), "{err}");
        assert_eq!(backend.refresh_calls, 1);
    }

    #[test]
    fn gate_refuses_no_game_title_loading_and_movie_only() {
        let mut s = MapSource::field();
        s.u8(SAVE_SOUNDTRACK_TYPE, 0);
        assert_eq!(gate(&s), None, "free field allows");
        assert_eq!(gate(&MapSource(HashMap::new())), Some("the game is not running"));
        let mut title = MapSource::field();
        title.u32(CURRENT_MAP, TITLE_MAP);
        assert_eq!(gate(&title), Some("the title screen is showing"));
        let mut opening = MapSource::field();
        opening.u32(CURRENT_MAP, OPENING_MAP);
        assert_eq!(gate(&opening), Some("no game is loaded"));
        let mut zero = MapSource::field();
        zero.u32(CURRENT_MAP, 0);
        assert_eq!(gate(&zero), Some("no game is loaded"));
        let mut loading = MapSource::field();
        loading.u32(0x00cc_9cd8, 0x2000_0000);
        loading.u8(0x2000_03a0, 1);
        assert_eq!(gate(&loading), Some("a loading screen is showing"));
        let mut movie = MapSource::field();
        movie.u32(0x00cd_ed3c, 0x3000_0000);
        movie.u8(0x3000_06d0, 1);
        assert_eq!(gate(&movie), Some("a movie is playing"));
        // Battle and menu states are fine: the switch applies there.
        let mut battle = MapSource::field();
        battle.u32(0x0112_a8e0, 1);
        battle.u32(0x0134_0824, 1);
        battle.u8(0x0132_5ba0, 0);
        assert_eq!(gate(&battle), None, "battle and open menus allow the switch");
    }

    #[test]
    fn refused_switch_writes_nothing_and_calls_nothing() {
        let mut backend = FakeBackend::new(0);
        for bad in [
            MapSource(HashMap::new()),
            {
                let mut m = MapSource::field();
                m.u32(CURRENT_MAP, TITLE_MAP);
                m
            },
            {
                let mut m = MapSource::field();
                m.u32(CURRENT_MAP, OPENING_MAP);
                m
            },
            {
                let mut m = MapSource::field();
                m.u32(G_PHYRE_APPLICATION, 0x2000_0000);
                m.u8(0x2000_03a0, 1);
                m
            },
            {
                let mut m = MapSource::field();
                m.u32(FMV_MANAGER, 0x3000_0000);
                m.u8(0x3000_06d0, 1);
                m
            },
        ] {
            let err = apply_checked(&bad, &mut backend, true).unwrap_err();
            assert!(!err.is_empty());
            assert!(backend.writes.is_empty(), "no write when refused");
            assert_eq!(backend.refresh_calls, 0, "no call when refused");
            assert_eq!(backend.bytes[&SAVE_SOUNDTRACK_TYPE], 0, "byte untouched");
        }
        let field = MapSource::field();
        apply_checked(&field, &mut backend, true).unwrap();
        assert_eq!(backend.writes, vec![(SAVE_SOUNDTRACK_TYPE, 1)]);
        assert_eq!(backend.refresh_calls, 1);
    }

    #[test]
    fn state_reports_value_available_and_reason() {
        let mut s = MapSource::field();
        s.u8(SAVE_SOUNDTRACK_TYPE, 1);
        assert_eq!(state(&s), json!({"value": 1, "available": true, "reason": null}));
        let mut title = MapSource::field();
        title.u32(CURRENT_MAP, TITLE_MAP);
        title.u8(SAVE_SOUNDTRACK_TYPE, 0);
        assert_eq!(state(&title), json!({"value": 0, "available": false, "reason": "the title screen is showing"}));
        assert_eq!(state(&MapSource(HashMap::new())), json!({"value": 0, "available": false, "reason": "the game is not running"}));
    }
}
