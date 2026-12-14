// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B354, ground-effects): read-only observer of the game's
// Render World To Texture ("RWTT") state on g_PhyreScene.

//! Captures the orthographic top-down floor camera parameters written by
//! `PhyreScene_setEnableRenderWorldToTexture` (`0x0066_d000`, called from
//! `movie_disp2` during ground-shatter battle moves such as Leaping Swing,
//! Double Reaper, Hellfire, Mega Flare, Earthquake, and Heave).
//!
//! Because FFXU skips the game's own 3D world renderer (`world_skip`),
//! `PostProcessManager_renderHDAO` (`0x0066_b560`, actually the RWTT pass)
//! does not produce a GPU texture. Observing `setEnableRenderWorldToTexture`
//! read-only lets Unity render the active battle map from the exact same
//! top-down orthographic camera into a 512x512 RenderTexture whenever RWTT
//! activates or updates (zero per-frame cost while inactive).

use std::sync::{Mutex, MutexGuard, OnceLock, PoisonError};

use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `PhyreScene_setEnableRenderWorldToTexture(this; on, m, f0..f7, n)` (`ret 0x2c`).
pub const SET_ENABLE_RWTT: u32 = 0x0066_d000;

/// Scene offsets (`ffx_prender::h3_glue15` and `h3_glue63`).
pub const OFF_MAP_CODE: u32 = 0xfaf4;
pub const OFF_ENABLED: u32 = 0xfc00;
pub const OFF_MATRIX: u32 = 0xfc04;
pub const OFF_LEFT: u32 = 0xfc44;
pub const OFF_BOTTOM: u32 = 0xfc4c;
pub const OFF_RIGHT: u32 = 0xfc54;
pub const OFF_TOP: u32 = 0xfc5c;

/// Wire magic (`"RWTT"`) and fixed byte length (16-byte header + 20 f32s).
pub const MAGIC: [u8; 4] = *b"RWTT";
pub const WIRE_LEN: usize = 96;

/// Snapshot of `PhyreScene`'s RWTT camera parameters.
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct State {
    pub generation: u32,
    pub enabled: bool,
    pub map_code: u32,
    pub matrix: [f32; 16],
    /// `[left, right, bottom, top]` before the x10 scale applied by `build_camera`.
    pub bounds: [f32; 4],
}

fn slot() -> MutexGuard<'static, State> {
    static STATE: OnceLock<Mutex<State>> = OnceLock::new();
    STATE
        .get_or_init(|| Mutex::new(State::default()))
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
}

/// Clears any stored RWTT state (called at boot/reset).
pub fn reset() {
    *slot() = State::default();
}

/// Registers the read-only post-observer hook before boot.
pub fn register(table: &mut Table) {
    assert!(table.chain(SET_ENABLE_RWTT, Link::Rust(on_set_enable_rwtt)));
}

fn on_set_enable_rwtt(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if e.is_main() && args.ecx != 0 {
        let arena = e.arena();
        let read = |at: u32, out: &mut [u8]| {
            if !arena.is_mapped(at, out.len()) {
                return false;
            }
            arena.read_bytes(at, out);
            true
        };
        observe_scene(args.ecx, &read);
    }
    ret
}

fn read_u8(read: &dyn Fn(u32, &mut [u8]) -> bool, at: u32) -> Option<u8> {
    let mut b = [0u8; 1];
    read(at, &mut b).then_some(b[0])
}

fn read_u32(read: &dyn Fn(u32, &mut [u8]) -> bool, at: u32) -> Option<u32> {
    let mut b = [0u8; 4];
    read(at, &mut b).then(|| u32::from_le_bytes(b))
}

fn read_f32(read: &dyn Fn(u32, &mut [u8]) -> bool, at: u32) -> Option<f32> {
    read_u32(read, at).map(f32::from_bits)
}

/// Reads `scene`'s RWTT fields from guest memory (read-only).
#[must_use]
pub fn read_scene(scene: u32, read: &dyn Fn(u32, &mut [u8]) -> bool) -> Option<State> {
    let enabled = read_u8(read, scene.wrapping_add(OFF_ENABLED))? != 0;
    let map_code = read_u32(read, scene.wrapping_add(OFF_MAP_CODE))?;
    let mut matrix = [0.0f32; 16];
    for (i, cell) in (0u32..).zip(matrix.iter_mut()) {
        *cell = read_f32(read, scene.wrapping_add(OFF_MATRIX + 4 * i))?;
    }
    let left = read_f32(read, scene.wrapping_add(OFF_LEFT))?;
    let right = read_f32(read, scene.wrapping_add(OFF_RIGHT))?;
    let bottom = read_f32(read, scene.wrapping_add(OFF_BOTTOM))?;
    let top = read_f32(read, scene.wrapping_add(OFF_TOP))?;
    Some(State {
        generation: 0,
        enabled,
        map_code,
        matrix,
        bounds: [left, right, bottom, top],
    })
}

/// Applies a read-only observation to `dst`, bumping `generation` whenever RWTT is enabled.
pub fn apply(dst: &mut State, observed: State) {
    let generation = if observed.enabled {
        dst.generation.wrapping_add(1).max(1)
    } else {
        dst.generation
    };
    *dst = State {
        generation,
        ..observed
    };
}

fn observe_scene(scene: u32, read: &dyn Fn(u32, &mut [u8]) -> bool) {
    if let Some(observed) = read_scene(scene, read) {
        let mut s = slot();
        apply(&mut s, observed);
    }
}

/// Current snapshot.
#[must_use]
pub fn current() -> State {
    *slot()
}

/// Encodes `s` into the 96-byte `"RWTT"` wire record.
#[must_use]
pub fn encode(s: &State) -> Vec<u8> {
    let mut out = Vec::with_capacity(WIRE_LEN);
    out.extend_from_slice(&MAGIC);
    out.extend_from_slice(&s.generation.to_le_bytes());
    out.extend_from_slice(&u32::from(s.enabled).to_le_bytes());
    out.extend_from_slice(&s.map_code.to_le_bytes());
    for v in s.matrix {
        out.extend_from_slice(&v.to_bits().to_le_bytes());
    }
    for v in s.bounds {
        out.extend_from_slice(&v.to_bits().to_le_bytes());
    }
    debug_assert_eq!(out.len(), WIRE_LEN);
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    fn put_u32(mem: &mut [u8], off: usize, v: u32) {
        mem[off..off + 4].copy_from_slice(&v.to_le_bytes());
    }

    fn put_f32(mem: &mut [u8], off: usize, v: f32) {
        put_u32(mem, off, v.to_bits());
    }

    #[test]
    fn reads_scene_tracks_generation_and_encodes_96_bytes() {
        let base = 0x1000_0000u32;
        let mut mem = vec![0u8; 0x10000];
        mem[OFF_ENABLED as usize] = 1;
        put_u32(&mut mem, OFF_MAP_CODE as usize, 0x0c04);
        for i in 0..16 {
            put_f32(&mut mem, OFF_MATRIX as usize + 4 * i, (i + 1) as f32);
        }
        put_f32(&mut mem, OFF_LEFT as usize, -12.5);
        put_f32(&mut mem, OFF_RIGHT as usize, 12.5);
        put_f32(&mut mem, OFF_BOTTOM as usize, -8.0);
        put_f32(&mut mem, OFF_TOP as usize, 8.0);

        let read = |at: u32, out: &mut [u8]| -> bool {
            let Some(off) = at.checked_sub(base).map(|o| o as usize) else {
                return false;
            };
            if off + out.len() > mem.len() {
                return false;
            }
            out.copy_from_slice(&mem[off..off + out.len()]);
            true
        };

        let obs = read_scene(base, &read).expect("valid scene");
        assert!(obs.enabled);
        assert_eq!(obs.map_code, 0x0c04);
        assert_eq!(obs.matrix[0], 1.0);
        assert_eq!(obs.matrix[15], 16.0);
        assert_eq!(obs.bounds, [-12.5, 12.5, -8.0, 8.0]);

        let mut st = State::default();
        apply(&mut st, obs);
        assert_eq!(st.generation, 1);
        assert!(st.enabled);

        let bytes = encode(&st);
        assert_eq!(bytes.len(), WIRE_LEN);
        assert_eq!(&bytes[0..4], b"RWTT");
        assert_eq!(u32::from_le_bytes(bytes[4..8].try_into().unwrap()), 1);
        assert_eq!(u32::from_le_bytes(bytes[8..12].try_into().unwrap()), 1);
        assert_eq!(u32::from_le_bytes(bytes[12..16].try_into().unwrap()), 0x0c04);
        assert_eq!(
            f32::from_bits(u32::from_le_bytes(bytes[80..84].try_into().unwrap())),
            -12.5
        );

        // Disabling clears enabled without bumping generation.
        apply(
            &mut st,
            State {
                enabled: false,
                ..obs
            },
        );
        assert_eq!(st.generation, 1);
        assert!(!st.enabled);

        // Re-enabling bumps generation to 2.
        apply(&mut st, obs);
        assert_eq!(st.generation, 2);
        assert!(st.enabled);
    }

    #[test]
    fn unmapped_scene_returns_none() {
        let read = |_: u32, _: &mut [u8]| false;
        assert!(read_scene(0x1000, &read).is_none());
    }
}
