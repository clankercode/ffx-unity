// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B28, battle-polish).

//! What an Overdrive mini-game shows while it runs, for FFXU to draw it
//! (`docs/formats/overdrive.md`).
//!
//! The game reads the player's presses and applies the result itself; FFXU
//! only draws. So this is a plain read of the game's own records at each
//! update's boundary on the game's main thread (a snapshot observer), nothing
//! written: the shared Overdrive timer (`TOBtlCtrlLimitTimer`, `0x0133f77c`..)
//! and the open window's record: Tidus's Swordplay (`TOBtlCtrlTidusLimitWindow`,
//! record from `0x0133d734`), Auron's Bushido (`0x0133d6f4`), Lulu's Fury
//! (`0x0133d708`), and Wakka's Slots (draw gate `0x0133c93f`, magic overlay PE
//! image base `0x00c64cac`, reel entries `0x0112be80`). Every read goes through
//! the arena's mapped-page check, so a bad pointer or address reads as 0.
//!
//! Addresses are `FFX.exe`'s (ffx-rust's `symbols/ffx.sym`; the functions are
//! ported in `ffx-system/src/btl.rs` and `ffx-battle/src/reel.rs`), plus RVAs
//! inside the loaded Wakka Slots magic overlay DLLs (`magic_0565`, `0644`,
//! `0691`..`0698`).

use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::actor::{ACTOR_SIZE, bridge::CHR_TOP};
use ffx_battle::save::{CommandFlag, bridge::SHARED_COMMANDS, command_flag};
use ffx_battle::state::bridge::STATUS;
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

use crate::battle::{Overlay, Source};

/// The shared timer: `u8` 1 opened, 2 running; then `f32`s.
const TIMER_STATE: u32 = 0x0133_f77c;
const TIMER_LIMIT: u32 = 0x0133_f78c;
const TIMER_LEFT: u32 = 0x0133_f790;
const TIMER_SHOWN: u32 = 0x0133_f794;
/// Tidus's window: its state (`i16`), then the bar's `i16`s from `+2` (start,
/// y, length, the zone's first and last point, its width, the marker, its
/// step) and the result (`u8`).
const TIDUS_STATE: u32 = 0x0133_d734;
const TIDUS_BAR: u32 = 0x0133_d736;
const TIDUS_RESULT: u32 = 0x0133_d6f3;
/// The window's last state (`MsMenuLimitSet_007b0470`, then 0).
const LAST_STATE: i16 = 10;
/// Auron's window: its state (`i16`), the result (`u8`), the place reached in
/// the sequence (`i16`), the sequence's length (`i32`) and its buttons (a
/// pointer to `u16` pad bits, 0xffff-ended, at most 16 in its 0x20 bytes).
const AURON_STATE: u32 = 0x0133_d6f4;
const AURON_RESULT: u32 = 0x0133_d6f2;
const AURON_AT: u32 = 0x0133_d6fc;
const AURON_LENGTH: u32 = 0x0133_d700;
const AURON_BUTTONS: u32 = 0x0133_d704;
/// Lulu's window: its state (`i16`, 1..9), the gauge and its full width
/// (`i16`s), the presses and the level (`u8`s), the directions so far (`u8`s
/// 4..7, their count an `i8`), and the control mode (`u32`, 0 the keyboard).
const LULU_STATE: u32 = 0x0133_d708;
const LULU_GAUGE: u32 = 0x0133_d71c;
const LULU_WIDTH: u32 = 0x0133_d70e;
const LULU_PRESSES: u32 = 0x0133_d71e;
const LULU_LEVEL: u32 = 0x0133_d71f;
const LULU_DIRS: u32 = 0x0133_d721;
const LULU_COUNT: u32 = 0x0133_d731;
const CONTROL_MODE: u32 = 0x00c5_8ef0;
/// Wakka's Slots: the draw gate (`TOBwakkStart` / `TOBwakkStop`), the loaded
/// magic overlay's ID and PE image base in the Arena, and `g_BtlReelEntries`
/// (four 4-byte records: `+0 u8 kind`, `+1 u8 hits`, `+2 u16 command`).
const BWAKK_ON: u32 = 0x0133_c93f;
const MAGIC_FILE_ID: u32 = 0x00c6_4ca0;
const MAGIC_FILE_HANDLE: u32 = 0x00c6_4cac;
const BTL_REEL_ENTRIES: u32 = 0x0112_be80;
/// Minimum plausible guest address for an overlay base or pointer (avoids low
/// garbage values; `u32::MAX` is also excluded).
const MIN_PTR: u32 = 0x0001_0000;
/// Wakka's battle actor index and Slots command ID range (`0x3074..=0x3077`:
/// Element, Attack, Status, Aurochs Reels).
const WAKKA_ACTOR: u32 = 4;
const WAKKA_REEL_CMD_FIRST: u16 = 0x3074;
const WAKKA_REEL_CMD_LAST: u16 = 0x3077;

/// Relative virtual addresses inside a loaded Wakka Slots PE magic overlay.
struct SlotsLayout {
    bwakk_draw: u32,
    bwakk_phase: u32,
    kinds: u32,
    cur_spin: u32,
    spin_count: u32,
    mgr_state: u32,
    spins: u32,
}

/// Layout A (land overlays, `UNDERWATER == 0` in `MsGetMagicEffNum`:
/// JP `magic_0565`, DE `0691`, FR `0693`, IT/ES `0695`, EN `0697`).
const SLOTS_LAYOUT_A: SlotsLayout = SlotsLayout {
    bwakk_draw: 0x0033_2648,
    bwakk_phase: 0x0014_d18c,
    kinds: 0x0014_d108,
    cur_spin: 0x0014_d118,
    spin_count: 0x0014_d11c,
    mgr_state: 0x0014_d120,
    spins: 0x0014_cf28,
};

/// Layout B (underwater overlays, `UNDERWATER != 0` in `MsGetMagicEffNum`:
/// JP `magic_0644`, DE `0692`, FR `0694`, IT/ES `0696`, EN `0698`).
const SLOTS_LAYOUT_B: SlotsLayout = SlotsLayout {
    bwakk_draw: 0x0033_1a58,
    bwakk_phase: 0x0033_1a4c,
    kinds: 0x0014_c640,
    cur_spin: 0x0014_c650,
    spin_count: 0x0014_c654,
    mgr_state: 0x0014_c658,
    spins: 0x0014_c460,
};

const fn slots_layout(magic_id: u32) -> Option<&'static SlotsLayout> {
    match magic_id {
        565 | 691 | 693 | 695 | 697 => Some(&SLOTS_LAYOUT_A),
        644 | 692 | 694 | 696 | 698 => Some(&SLOTS_LAYOUT_B),
        _ => None,
    }
}

/// At most this many of a sequence's buttons or Lulu's directions are kept.
pub const SEQUENCE: usize = 16;
/// Reels in a Wakka Slots spin, and maximum symbols per reel strip.
pub const SLOTS_REELS: usize = 3;
pub const SLOTS_STRIP_MAX: usize = 12;

/// Which mini-game runs.
pub const NONE: u8 = 0;
pub const SWORDPLAY: u8 = 1;
pub const BUSHIDO: u8 = 2;
pub const FURY: u8 = 3;
pub const SLOTS: u8 = 4;

/// The encoding's first four bytes, its version and its size.
pub const MAGIC: [u8; 4] = *b"FXOD";
pub const VERSION: u16 = 3;
pub const BYTES: usize = 208;

/// One reel of Wakka's Slots mini-game.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct SlotsReel {
    /// 16.16 fixed-point strip position.
    pub pos: i32,
    /// 16.16 fixed-point velocity.
    pub vel: i32,
    /// 16.16 fixed-point target stop position.
    pub stop_pos: i32,
    /// 0 stopped, 1 accel, 2 spinning, 3 aligning, 4 bouncing.
    pub reel_state: u8,
    /// Active strip length (`0..=12`).
    pub strip_len: u8,
    /// Visual shimmer offset (`-3..=3`).
    pub shimmer: i8,
    /// Center payline symbol (`strip[((pos >> 16) + 1) % strip_len]`, or `0xff`
    /// when `strip_len == 0` in a Slots snapshot; `0` for non-Slots snapshots).
    pub center_symbol: u8,
    /// Symbol IDs along the reel strip (unused entries `0xff` in a Slots
    /// snapshot; `0` for non-Slots snapshots).
    pub strip: [u8; SLOTS_STRIP_MAX],
}

/// One update's Overdrive window.
#[derive(Debug, Clone, Copy, PartialEq, Default)]
pub struct Window {
    pub update: u32,
    /// [`NONE`], [`SWORDPLAY`], [`BUSHIDO`], [`FURY`] or [`SLOTS`].
    pub kind: u8,
    /// The window's own state (1..10, Fury's 1..9, Slots' normalized 1..6; see
    /// the doc's state tables).
    pub state: i16,
    /// The shared timer: its state, the limit, the time left and the time
    /// the game shows (with its flickering hundredths).
    pub timer: u8,
    pub limit: f32,
    pub left: f32,
    pub shown: f32,
    /// Swordplay's bar: start, y, length, the zone's first and last point,
    /// its width, the marker and its step (the game's own units).
    pub bar: [i16; 8],
    /// 1 hit (Swordplay), the whole sequence (Bushido), or matched (Slots when
    /// `state >= 4`), 0 not (yet).
    pub result: u8,
    /// Bushido: the buttons to press (pad bits), how many, and how many of
    /// them are pressed so far.
    pub buttons: [u16; SEQUENCE],
    pub length: u8,
    pub at: i16,
    /// Fury: the gauge and its full width, the presses and the level (the
    /// hits), the directions so far (4 right, 5 down, 6 left, 7 up) and the
    /// control mode (0 the keyboard: Left and Right in turn; else the stick).
    pub gauge: i16,
    pub width: i16,
    pub presses: u8,
    pub level: u8,
    pub dirs: [u8; SEQUENCE],
    pub dir_count: u8,
    pub control: u8,
    /// Slots (Wakka): reel kind (`0` Element, `1` Attack, `2` Status, `3` Aurochs),
    /// overlay phase (`0..=4`), active reel (`0..=3`), matched flag (`0` or `1`),
    /// spin visibility (`0` or `1`), active spin index (`0..=3`), spin count
    /// (`0..=4`), step state (`0..=4`), loaded magic overlay ID, window X offset,
    /// max velocity (16.16 FP), resolved `g_BtlReelEntries` result (`kind`, `hits`,
    /// `command`), and the three reels' strips and live positions.
    pub reel_kind: u8,
    pub bwakk_phase: u8,
    pub active_reel: u8,
    pub matched: u8,
    pub spin_visible: u8,
    pub spin_index: u8,
    pub spin_count: u8,
    pub step_state: u8,
    pub magic_id: u16,
    pub window_x: i16,
    pub max_vel: i32,
    pub result_kind: u8,
    pub result_hits: u8,
    pub result_command: u16,
    pub reels: [SlotsReel; SLOTS_REELS],
}

fn read_slots(mem: &impl Mem, w: &mut Window) {
    let bwakk_on: u8 = mem.read(BWAKK_ON);
    let magic_id: u32 = mem.read(MAGIC_FILE_ID);
    let magic_handle: u32 = mem.read(MAGIC_FILE_HANDLE);
    let Some(layout) = slots_layout(magic_id) else {
        return;
    };
    if magic_handle < MIN_PTR || magic_handle == u32::MAX {
        return;
    }
    let bwakk_draw: u32 = mem.read(magic_handle.wrapping_add(layout.bwakk_draw));
    let bwakk_phase: u32 = mem.read(magic_handle.wrapping_add(layout.bwakk_phase));
    if bwakk_on == 0 && (bwakk_draw == 0 || bwakk_phase > 2) {
        return;
    }

    w.kind = SLOTS;
    w.magic_id = u16::try_from(magic_id).unwrap_or(0);
    w.bwakk_phase = u8::try_from(bwakk_phase.min(255)).unwrap_or(255);
    for reel in &mut w.reels {
        reel.center_symbol = 0xff;
        reel.strip = [0xff; SLOTS_STRIP_MAX];
    }

    let spin_count_i32 = mem
        .read::<i32>(magic_handle.wrapping_add(layout.spin_count))
        .clamp(0, 4);
    let spin_count = u8::try_from(spin_count_i32).unwrap_or(0);
    let cur_spin: i32 = mem.read(magic_handle.wrapping_add(layout.cur_spin));
    let mgr_state: u32 = mem.read(magic_handle.wrapping_add(layout.mgr_state));
    w.spin_count = spin_count;
    let idx: u32 = if spin_count > 0 {
        u32::try_from(cur_spin.clamp(0, i32::from(spin_count) - 1)).unwrap_or(0)
    } else {
        0
    };
    w.spin_index = u8::try_from(idx).unwrap_or(0);

    if bwakk_phase >= 2 && spin_count > 0 {
        let kind = mem
            .read::<u32>(magic_handle.wrapping_add(layout.kinds).wrapping_add(4 * idx))
            .min(3);
        w.reel_kind = u8::try_from(kind).unwrap_or(0);

        let spin = magic_handle
            .wrapping_add(layout.spins)
            .wrapping_add(0x78 * idx);
        w.spin_visible = u8::from(mem.read::<u32>(spin.wrapping_add(0x74)) != 0);
        w.step_state = u8::try_from(mem.read::<u32>(spin.wrapping_add(0x68)).min(4)).unwrap_or(4);
        w.active_reel = u8::try_from(mem.read::<u32>(spin.wrapping_add(0x64)).min(3)).unwrap_or(3);
        w.matched = u8::from(mem.read::<u32>(spin.wrapping_add(0x70)) != 0);
        w.max_vel = mem.read(spin.wrapping_add(0x54));
        let window_x = mem
            .read::<i32>(spin.wrapping_add(0x58))
            .clamp(i32::from(i16::MIN), i32::from(i16::MAX));
        w.window_x = i16::try_from(window_x).unwrap_or(0);

        for (k, dst) in (0u32..).zip(w.reels.iter_mut()) {
            let reel = spin.wrapping_add(0x1c * k);
            let strip_ptr: u32 = mem.read(reel);
            if strip_ptr < MIN_PTR || strip_ptr == u32::MAX {
                continue;
            }
            let len: i32 = mem.read(strip_ptr);
            let syms_ptr: u32 = mem.read(strip_ptr.wrapping_add(4));
            if !(1..=i32::try_from(SLOTS_STRIP_MAX).unwrap_or(12)).contains(&len)
                || syms_ptr < MIN_PTR
                || syms_ptr == u32::MAX
            {
                continue;
            }
            let len_u = usize::try_from(len).unwrap_or(0);
            dst.strip_len = u8::try_from(len).unwrap_or(0);
            for (j, sym) in (0u32..).zip(dst.strip[..len_u].iter_mut()) {
                *sym = mem.read(syms_ptr.wrapping_add(j));
            }
            dst.pos = mem.read(reel.wrapping_add(0x04));
            dst.vel = mem.read(reel.wrapping_add(0x08));
            dst.stop_pos = mem.read(reel.wrapping_add(0x10));
            let shimmer = mem.read::<i32>(reel.wrapping_add(0x14)).clamp(-3, 3);
            dst.shimmer = i8::try_from(shimmer).unwrap_or(0);
            dst.reel_state =
                u8::try_from(mem.read::<u32>(reel.wrapping_add(0x18)).min(4)).unwrap_or(4);
            let top = (dst.pos >> 16).rem_euclid(len);
            let center = usize::try_from((top + 1) % len).unwrap_or(0);
            dst.center_symbol = dst.strip[center];
        }
    } else {
        let chr_top = CHR_TOP.get(mem);
        if chr_top >= MIN_PTR && chr_top != u32::MAX {
            let cmd: u16 = mem.read(chr_top.wrapping_add(WAKKA_ACTOR * ACTOR_SIZE + 0xf5c));
            if (WAKKA_REEL_CMD_FIRST..=WAKKA_REEL_CMD_LAST).contains(&cmd) {
                w.reel_kind = u8::try_from(cmd - WAKKA_REEL_CMD_FIRST).unwrap_or(0);
            }
        }
    }

    w.state = if bwakk_phase < 2 || spin_count == 0 || (mgr_state == 0 && w.spin_visible == 0) {
        1
    } else if bwakk_phase >= 3 || mgr_state >= 2 || w.step_state >= 4 {
        6
    } else {
        i16::from(w.step_state) + 2
    };
    w.result = if w.state >= 4 { w.matched } else { 0 };

    // `reel_phases` arm 1 sets `mgr_state = 2` while `bwakk_phase == 2`; `MsSetReelResult`
    // is not called until the next frame in arm 2, after which `bwakk_phase` advances to 3.
    if bwakk_phase >= 3 {
        let entry = BTL_REEL_ENTRIES + 4 * u32::from(w.reel_kind.min(3));
        w.result_kind = mem.read(entry);
        w.result_hits = mem.read(entry + 1);
        w.result_command = mem.read(entry + 2);
    }
}

/// Reads the window of `update` from the game's memory (nothing written).
#[must_use]
pub fn read<S: Source>(source: &S, update: u32) -> Window {
    let mem = Overlay::new(source);
    let mut w = Window {
        update,
        ..Window::default()
    };
    if STATUS.get(&mem) == 0 {
        return w;
    }
    let state: i16 = mem.read(TIDUS_STATE);
    if (1..=LAST_STATE).contains(&state) {
        w.kind = SWORDPLAY;
        w.state = state;
        for (k, v) in (0u32..).zip(w.bar.iter_mut()) {
            *v = mem.read(TIDUS_BAR + 2 * k);
        }
        w.result = mem.read(TIDUS_RESULT);
    } else if let state @ 1..=LAST_STATE = mem.read::<i16>(AURON_STATE) {
        w.kind = BUSHIDO;
        w.state = state;
        w.result = mem.read(AURON_RESULT);
        w.at = mem.read(AURON_AT);
        let length = mem.read::<i32>(AURON_LENGTH).clamp(0, SEQUENCE as i32);
        w.length = u8::try_from(length).unwrap_or(0);
        let buttons: u32 = mem.read(AURON_BUTTONS);
        if buttons != 0 {
            for (k, b) in (0u32..).zip(w.buttons.iter_mut().take(usize::from(w.length))) {
                *b = mem.read(buttons.wrapping_add(2 * k));
            }
        }
    } else if let state @ 1..=9 = mem.read::<i16>(LULU_STATE) {
        w.kind = FURY;
        w.state = state;
        w.gauge = mem.read(LULU_GAUGE);
        w.width = mem.read(LULU_WIDTH);
        w.presses = mem.read(LULU_PRESSES);
        w.level = mem.read(LULU_LEVEL);
        w.dir_count = u8::try_from(mem.read::<i8>(LULU_COUNT).clamp(0, SEQUENCE as i8)).unwrap_or(0);
        for (k, d) in (0u32..).zip(w.dirs.iter_mut()) {
            *d = mem.read(LULU_DIRS + k);
        }
        w.control = u8::from(mem.read::<u32>(CONTROL_MODE) != 0);
    } else {
        read_slots(&mem, &mut w);
    }
    if w.kind != NONE {
        w.timer = mem.read(TIMER_STATE);
        let finite = |v: f32| if v.is_finite() { v } else { 0.0 };
        w.limit = finite(mem.read(TIMER_LIMIT));
        w.left = finite(mem.read(TIMER_LEFT));
        w.shown = finite(mem.read(TIMER_SHOWN));
    }
    w
}

/// The window as bytes (little-endian; `native/include/ffx_unity_battle.h`).
#[must_use]
pub fn encode(w: &Window) -> [u8; BYTES] {
    let mut b = Vec::with_capacity(BYTES);
    b.extend(MAGIC);
    b.extend(VERSION.to_le_bytes());
    b.extend(u16::try_from(BYTES).unwrap_or(0).to_le_bytes());
    b.extend(w.update.to_le_bytes());
    b.extend([w.kind, w.timer]);
    b.extend(w.state.to_le_bytes());
    for v in [w.limit, w.left, w.shown] {
        b.extend(v.to_le_bytes());
    }
    for v in w.bar {
        b.extend(v.to_le_bytes());
    }
    b.push(w.result);
    b.push(w.length);
    b.extend(w.at.to_le_bytes());
    for v in w.buttons {
        b.extend(v.to_le_bytes());
    }
    b.extend(w.gauge.to_le_bytes());
    b.extend(w.width.to_le_bytes());
    b.extend([w.presses, w.level, w.dir_count, w.control]);
    b.extend(w.dirs);
    debug_assert_eq!(b.len(), 104);
    b.extend([
        w.reel_kind,
        w.bwakk_phase,
        w.active_reel,
        w.matched,
        w.spin_visible,
        w.spin_index,
        w.spin_count,
        w.step_state,
    ]);
    b.extend(w.magic_id.to_le_bytes());
    b.extend(w.window_x.to_le_bytes());
    b.extend(w.max_vel.to_le_bytes());
    b.extend([w.result_kind, w.result_hits]);
    b.extend(w.result_command.to_le_bytes());
    for r in w.reels {
        b.extend(r.pos.to_le_bytes());
        b.extend(r.vel.to_le_bytes());
        b.extend(r.stop_pos.to_le_bytes());
        b.extend([
            r.reel_state,
            r.strip_len,
            r.shimmer.to_le_bytes()[0],
            r.center_symbol,
        ]);
        b.extend(r.strip);
    }
    debug_assert_eq!(b.len(), BYTES);
    let mut out = [0u8; BYTES];
    out.copy_from_slice(&b);
    out
}

/// Self-checks only: unlocks all four of Wakka's Slots commands
/// (`0x3074..=0x3077`: Element, Attack, Status, Aurochs Reels) in `g_SaveData`'s
/// shared command flags (`ffx_battle::save::bridge::SHARED_COMMANDS`,
/// `0x0113_07fc`). Refused unless `self_check` (`self_check_running`).
pub fn unlock_wakka_reels_for_self_check(
    mem: &mut impl Mem,
    self_check: bool,
) -> Result<String, String> {
    if !self_check {
        return Err("unlock Wakka reels refused: no self-check is running".into());
    }
    let base = SHARED_COMMANDS.ptr(mem).addr;
    for cmd in u32::from(WAKKA_REEL_CMD_FIRST)..=u32::from(WAKKA_REEL_CMD_LAST) {
        if let Some(CommandFlag::Shared(word, bit)) = command_flag(cmd) {
            let at = base.wrapping_add(2 * word);
            let prev: u16 = mem.read(at);
            mem.write(at, prev | (1u16 << bit));
        }
    }
    Ok("unlocked Wakka Slots reels (0x3074..=0x3077) for the self-check".into())
}

/// Whether lane B28's Overdrive self-check runs: one of the process's
/// arguments is `--selftest-overdrive` (whole, or with `=`). It may have the
/// native library fill an Overdrive gauge, as the battle UI's check does
/// (`crate::battle::fill_gauge_for_self_check`).
#[must_use]
pub fn self_check_running<A: AsRef<std::ffi::OsStr>>(args: impl IntoIterator<Item = A>) -> bool {
    args.into_iter().any(|a| {
        a.as_ref()
            .to_str()
            .is_some_and(|a| a == "--selftest-overdrive" || a.starts_with("--selftest-overdrive="))
    })
}

fn newest() -> &'static Mutex<Window> {
    static W: OnceLock<Mutex<Window>> = OnceLock::new();
    W.get_or_init(Mutex::default)
}

/// The newest update's window.
#[must_use]
pub fn window() -> Window {
    *newest().lock().unwrap_or_else(PoisonError::into_inner)
}

/// Registers the observer that reads each update's window.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        let w = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| read(&arena, snap.update)))
            .unwrap_or(Window {
                update: snap.update,
                ..Window::default()
            });
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = w;
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::collections::HashMap;

    /// `ffx_battle`'s `STATUS` (`i8`, not 0 while a battle runs).
    const BATTLE_STATUS: u32 = 0x0112_a8e0;

    #[test]
    fn the_battle_status_is_ffx_battles() {
        assert_eq!(STATUS.sym, BATTLE_STATUS);
    }

    #[derive(Default)]
    struct Fake(RefCell<HashMap<u32, u8>>);

    impl Fake {
        fn put(&self, at: u32, bytes: &[u8]) {
            let mut m = self.0.borrow_mut();
            for (i, b) in (0u32..).zip(bytes) {
                m.insert(at + i, *b);
            }
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let m = self.0.borrow();
            for (i, o) in (0u32..).zip(out.iter_mut()) {
                *o = m.get(&(addr + i)).copied().unwrap_or(0);
            }
            true
        }
    }

    /// A battle with Swordplay's bar running, as ffx-rust's replay saw it at
    /// 1280x720 (level 0: the marker at 129, one step of 11 from 118, over
    /// 275; the zone 243..267, 24 wide).
    fn swordplay() -> Fake {
        let f = Fake::default();
        f.put(BATTLE_STATUS, &[1]);
        f.put(TIDUS_STATE, &4i16.to_le_bytes());
        for (k, v) in (0u32..).zip([118i16, 400, 275, 243, 267, 24, 129, 11]) {
            f.put(TIDUS_BAR + 2 * k, &v.to_le_bytes());
        }
        f.put(TIMER_STATE, &[2]);
        f.put(TIMER_LIMIT, &3.0f32.to_le_bytes());
        f.put(TIMER_LEFT, &2.5f32.to_le_bytes());
        f.put(TIMER_SHOWN, &2.53f32.to_le_bytes());
        f
    }

    #[test]
    fn the_swordplay_bar_is_read_as_the_game_keeps_it() {
        let w = read(&swordplay(), 77);
        assert_eq!((w.update, w.kind, w.state, w.timer, w.result), (77, SWORDPLAY, 4, 2, 0));
        assert_eq!(w.bar, [118, 400, 275, 243, 267, 24, 129, 11]);
        assert!((w.limit - 3.0).abs() < 1e-6 && (w.left - 2.5).abs() < 1e-6 && (w.shown - 2.53).abs() < 1e-6);
    }

    #[test]
    fn no_window_outside_a_battle_or_before_and_after_the_bar() {
        let f = swordplay();
        f.put(BATTLE_STATUS, &[0]);
        assert_eq!(read(&f, 1).kind, NONE, "no battle");
        let f = swordplay();
        f.put(TIDUS_STATE, &0i16.to_le_bytes());
        let w = read(&f, 2);
        assert_eq!((w.kind, w.bar, w.timer), (NONE, [0; 8], 0), "state 0: closed, nothing else read");
        f.put(TIDUS_STATE, &11i16.to_le_bytes());
        assert_eq!(read(&f, 3).kind, NONE, "a state past 10 is not the window");
    }

    #[test]
    fn a_hit_and_a_broken_timer_read_safely() {
        let f = swordplay();
        f.put(TIDUS_STATE, &6i16.to_le_bytes());
        f.put(TIDUS_RESULT, &[1]);
        f.put(TIMER_LEFT, &f32::NAN.to_le_bytes());
        let w = read(&f, 9);
        assert_eq!((w.state, w.result), (6, 1));
        assert!(w.left.abs() < f32::EPSILON, "a NaN time reads as 0");
    }

    #[test]
    fn only_the_overdrive_check_counts_as_running() {
        assert!(self_check_running(["ffxu", "--selftest-overdrive"]));
        assert!(self_check_running(["ffxu", "--selftest-overdrive=1"]));
        assert!(!self_check_running(["ffxu", "--selftest-overdrivex", "--overdrive-clip=x"]));
        assert!(!self_check_running(["ffxu", "--devsave=7"]));
    }

    #[test]
    fn the_encoding_is_fixed_at_208_bytes() {
        let w = read(&swordplay(), 0x0102_0304);
        let b = encode(&w);
        assert_eq!(b.len(), 208);
        assert_eq!(&b[0..4], b"FXOD");
        assert_eq!(u16::from_le_bytes([b[4], b[5]]), 3);
        assert_eq!(usize::from(u16::from_le_bytes([b[6], b[7]])), BYTES);
        assert_eq!(u32::from_le_bytes([b[8], b[9], b[10], b[11]]), 0x0102_0304);
        assert_eq!((b[12], b[13], i16::from_le_bytes([b[14], b[15]])), (SWORDPLAY, 2, 4));
        assert!((f32::from_le_bytes([b[20], b[21], b[22], b[23]]) - 2.5).abs() < 1e-6);
        let bar: Vec<i16> = (0..8).map(|k| i16::from_le_bytes([b[28 + 2 * k], b[29 + 2 * k]])).collect();
        assert_eq!(bar, [118, 400, 275, 243, 267, 24, 129, 11]);
        assert_eq!(b[44], 0);
        assert!(
            b[45..].iter().all(|&x| x == 0),
            "no Bushido, Fury or Slots fields for Swordplay"
        );
    }

    /// Auron's Dragon Fang as the game keeps it: four buttons, two pressed.
    fn bushido() -> Fake {
        let f = Fake::default();
        f.put(BATTLE_STATUS, &[1]);
        f.put(AURON_STATE, &4i16.to_le_bytes());
        f.put(AURON_AT, &2i16.to_le_bytes());
        f.put(AURON_LENGTH, &4i32.to_le_bytes());
        f.put(AURON_BUTTONS, &0x0200_0000u32.to_le_bytes());
        for (k, v) in (0u32..).zip([0x4000u16, 0x8000, 0x1000, 0x2000, 0xffff]) {
            f.put(0x0200_0000 + 2 * k, &v.to_le_bytes());
        }
        f
    }

    #[test]
    fn bushidos_sequence_and_place_are_read() {
        let w = read(&bushido(), 5);
        assert_eq!((w.kind, w.state, w.length, w.at), (BUSHIDO, 4, 4, 2));
        assert_eq!(&w.buttons[..5], &[0x4000, 0x8000, 0x1000, 0x2000, 0]);
        let b = encode(&w);
        assert_eq!((b[12], b[45], i16::from_le_bytes([b[46], b[47]])), (BUSHIDO, 4, 2));
        assert_eq!(u16::from_le_bytes([b[48], b[49]]), 0x4000);
        assert_eq!(u16::from_le_bytes([b[54], b[55]]), 0x2000);
        // a sequence longer than 16 is cut there; no pointer reads nothing
        let f = bushido();
        f.put(AURON_LENGTH, &40i32.to_le_bytes());
        f.put(AURON_BUTTONS, &0u32.to_le_bytes());
        let w = read(&f, 6);
        assert_eq!((w.length, w.buttons), (16, [0; SEQUENCE]));
    }

    /// A source that maps nothing at or above `limit`, as the arena refuses an
    /// unmapped read.
    struct Holes<'a>(&'a Fake, u32);

    impl Source for Holes<'_> {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            u64::from(addr) + out.len() as u64 <= u64::from(self.1) && self.0.read(addr, out)
        }
    }

    #[test]
    fn garbage_counts_and_pointers_read_safely() {
        // Auron: a negative length is none; a pointer past the mapped memory reads 0s
        let f = bushido();
        f.put(AURON_LENGTH, &(-5i32).to_le_bytes());
        assert_eq!(read(&f, 1).length, 0);
        f.put(AURON_LENGTH, &4i32.to_le_bytes());
        f.put(AURON_BUTTONS, &0xffff_fffeu32.to_le_bytes());
        let w = read(&Holes(&f, 0x0400_0000), 2);
        assert_eq!((w.kind, w.length, w.buttons), (BUSHIDO, 4, [0; SEQUENCE]));
        // Lulu: a negative count is 0, a large one at most 16
        let f = Fake::default();
        f.put(BATTLE_STATUS, &[1]);
        f.put(LULU_STATE, &4i16.to_le_bytes());
        f.put(LULU_COUNT, &[0xfd]);
        assert_eq!(read(&f, 3).dir_count, 0);
        f.put(LULU_COUNT, &[100]);
        assert_eq!(read(&f, 4).dir_count, 16);
    }

    #[test]
    fn furys_gauge_level_and_turns_are_read() {
        let f = Fake::default();
        f.put(BATTLE_STATUS, &[1]);
        f.put(LULU_STATE, &4i16.to_le_bytes());
        f.put(LULU_GAUGE, &90i16.to_le_bytes());
        f.put(LULU_WIDTH, &480i16.to_le_bytes());
        f.put(LULU_PRESSES, &[7, 3]);
        f.put(LULU_DIRS, &[4, 5, 6]);
        f.put(LULU_COUNT, &[3]);
        f.put(CONTROL_MODE, &1u32.to_le_bytes());
        let w = read(&f, 8);
        assert_eq!((w.kind, w.state, w.gauge, w.width, w.presses, w.level), (FURY, 4, 90, 480, 7, 3));
        assert_eq!((w.dir_count, &w.dirs[..4], w.control), (3, &[4, 5, 6, 0][..], 1));
        let b = encode(&w);
        assert_eq!((i16::from_le_bytes([b[80], b[81]]), i16::from_le_bytes([b[82], b[83]])), (90, 480));
        assert_eq!(&b[84..91], &[7, 3, 3, 1, 4, 5, 6]);
        // Lulu's window ends at 9; Tidus's wins when both are set (one runs at a time)
        f.put(LULU_STATE, &10i16.to_le_bytes());
        assert_eq!(read(&f, 9).kind, NONE);
        let both = swordplay();
        both.put(LULU_STATE, &4i16.to_le_bytes());
        assert_eq!(read(&both, 9).kind, SWORDPLAY);
    }

    const OVERLAY_BASE: u32 = 0x1000_0000;
    const STRIP_BASE: u32 = 0x1000_e000;

    fn put_u32(f: &Fake, at: u32, v: u32) {
        f.put(at, &v.to_le_bytes());
    }

    fn put_i32(f: &Fake, at: u32, v: i32) {
        f.put(at, &v.to_le_bytes());
    }

    fn put_strip(f: &Fake, hdr_at: u32, syms_at: u32, syms: &[u8]) {
        put_i32(f, hdr_at, i32::try_from(syms.len()).unwrap());
        put_u32(f, hdr_at + 4, syms_at);
        f.put(syms_at, syms);
    }

    /// Builds a battle with Wakka's Slots active for `magic_id` and `reel_kind`
    /// (`0` Element, `1` Attack, `2` Status, `3` Aurochs) using the real strips.
    fn slots_fixture(magic_id: u32, reel_kind: u32) -> Fake {
        let layout = slots_layout(magic_id).expect("valid Wakka Slots magic ID");
        let f = Fake::default();
        f.put(BATTLE_STATUS, &[1]);
        f.put(BWAKK_ON, &[1]);
        put_u32(&f, MAGIC_FILE_ID, magic_id);
        put_u32(&f, MAGIC_FILE_HANDLE, OVERLAY_BASE);
        put_u32(&f, OVERLAY_BASE + layout.bwakk_draw, 1);
        put_u32(&f, OVERLAY_BASE + layout.bwakk_phase, 2);
        put_u32(&f, OVERLAY_BASE + layout.kinds, reel_kind);
        put_i32(&f, OVERLAY_BASE + layout.cur_spin, 0);
        put_i32(&f, OVERLAY_BASE + layout.spin_count, 1);
        put_u32(&f, OVERLAY_BASE + layout.mgr_state, 1);

        let spin = OVERLAY_BASE + layout.spins;
        let strips: [&[u8]; 3] = match reel_kind {
            0 => [
                &[0, 1, 2, 3, 0, 1, 2, 3],
                &[3, 3, 2, 2, 0, 0, 1, 1],
                &[0, 0, 1, 1, 2, 2, 3, 3],
            ],
            1 => [
                &[5, 5, 6, 6, 5, 5, 6, 6],
                &[5, 5, 6, 6, 5, 5, 6, 6],
                &[5, 4, 6, 4, 5, 4, 6, 4],
            ],
            2 => [
                &[7, 7, 7, 8, 8, 8, 9, 9, 9],
                &[8, 8, 9, 9, 7, 7],
                &[9, 9, 7, 7, 8, 8],
            ],
            _ => [
                &[0, 10, 1, 10, 2, 3, 7, 8, 9, 10],
                &[0, 10, 7, 10, 1, 8, 2, 9, 3, 10],
                &[3, 10, 9, 10, 2, 8, 1, 7, 0, 10],
            ],
        };
        for (k, syms) in strips.iter().enumerate() {
            let k_u32 = u32::try_from(k).unwrap();
            let hdr = STRIP_BASE + k_u32 * 8;
            let buf = STRIP_BASE + 0x100 + k_u32 * 16;
            put_strip(&f, hdr, buf, syms);
            let r = spin + 0x1c * k_u32;
            put_u32(&f, r, hdr);
            put_i32(&f, r + 0x04, (i32::try_from(k).unwrap() + 1) << 16);
            put_i32(&f, r + 0x08, 0x0000_3000 - i32::try_from(k).unwrap() * 0x0800);
            put_i32(&f, r + 0x10, (i32::try_from(k).unwrap() + 2) << 16);
            put_i32(&f, r + 0x14, i32::try_from(k).unwrap() - 1);
            put_u32(&f, r + 0x18, if k == 0 { 0 } else { 2 });
        }
        put_i32(&f, spin + 0x54, 0x0000_3000);
        put_i32(&f, spin + 0x58, 0x00a2);
        put_u32(&f, spin + 0x64, 1);
        put_u32(&f, spin + 0x68, 1);
        put_u32(&f, spin + 0x70, 0);
        put_u32(&f, spin + 0x74, 1);

        f.put(TIMER_STATE, &[2]);
        f.put(TIMER_LIMIT, &20.0f32.to_le_bytes());
        f.put(TIMER_LEFT, &17.5f32.to_le_bytes());
        f.put(TIMER_SHOWN, &17.54f32.to_le_bytes());
        f
    }

    #[test]
    fn slots_layout_a_all_four_reels_are_read() {
        for id in [565, 691, 693, 695, 697] {
            assert!(slots_layout(id).is_some(), "Layout A magic {id}");
        }
        for (reel_kind, expected_lens, expected_centers) in [
            (0u32, [8u8, 8, 8], [2u8, 2, 2]),
            (1, [8, 8, 8], [6, 6, 5]),
            (2, [9, 6, 6], [7, 9, 8]),
            (3, [10, 10, 10], [1, 10, 2]),
        ] {
            let f = slots_fixture(697, reel_kind);
            let w = read(&f, 100 + reel_kind);
            assert_eq!(w.kind, SLOTS);
            assert_eq!(w.magic_id, 697);
            assert_eq!(w.reel_kind, u8::try_from(reel_kind).unwrap());
            assert_eq!(w.bwakk_phase, 2);
            assert_eq!(w.state, 3);
            assert_eq!(w.step_state, 1);
            assert_eq!(w.active_reel, 1);
            assert_eq!(w.spin_visible, 1);
            assert_eq!(w.spin_index, 0);
            assert_eq!(w.spin_count, 1);
            assert_eq!(w.max_vel, 0x3000);
            assert_eq!(w.window_x, 0xa2);
            assert_eq!(w.timer, 2);
            assert!((w.limit - 20.0).abs() < 1e-6 && (w.left - 17.5).abs() < 1e-6);
            for k in 0..SLOTS_REELS {
                assert_eq!(w.reels[k].strip_len, expected_lens[k], "kind {reel_kind} reel {k}");
                assert_eq!(w.reels[k].center_symbol, expected_centers[k], "kind {reel_kind} reel {k}");
                assert!(
                    w.reels[k].strip[usize::from(expected_lens[k])..]
                        .iter()
                        .all(|&s| s == 0xff),
                    "unused strip entries must be 0xff"
                );
            }
        }
    }

    #[test]
    fn slots_layout_b_overlays_are_read() {
        for id in [644, 692, 694, 696, 698] {
            let f = slots_fixture(id, 1);
            let w = read(&f, id);
            assert_eq!(w.kind, SLOTS, "Layout B magic {id}");
            assert_eq!(w.magic_id, u16::try_from(id).unwrap());
            assert_eq!(w.reel_kind, 1);
            assert_eq!(w.state, 3);
            assert_eq!(w.reels[0].strip[..8], [5, 5, 6, 6, 5, 5, 6, 6]);
            assert_eq!(w.reels[2].strip[..8], [5, 4, 6, 4, 5, 4, 6, 4]);
            assert_eq!(w.reels[2].center_symbol, 5);
        }
        // Unrelated magic ID must not activate Slots.
        let f = slots_fixture(698, 0);
        put_u32(&f, MAGIC_FILE_ID, 481);
        assert_eq!(read(&f, 1).kind, NONE);
    }

    #[test]
    fn slots_fxod_v3_encoding_round_trip_matches_exact_byte_layout() {
        let f = slots_fixture(697, 3);
        let layout = slots_layout(697).unwrap();
        let spin = OVERLAY_BASE + layout.spins;
        // Exercise signed values (negative window_x, negative pos/vel/stop_pos, negative shimmer)
        // and resolved result fields.
        put_i32(&f, spin + 0x58, -140);
        put_u32(&f, spin + 0x64, 3);
        put_u32(&f, spin + 0x68, 2);
        put_u32(&f, spin + 0x70, 1);
        put_u32(&f, OVERLAY_BASE + layout.mgr_state, 2);
        put_u32(&f, OVERLAY_BASE + layout.bwakk_phase, 3);
        put_i32(&f, spin + 0x04, -0x0001_8000);
        put_i32(&f, spin + 0x08, -0x0000_1234);
        put_i32(&f, spin + 0x10, -0x0002_0000);
        put_i32(&f, spin + 0x14, -3);
        put_u32(&f, spin + 0x18, 4);
        // Result in g_BtlReelEntries[3] (Aurochs Reels).
        let entry = BTL_REEL_ENTRIES + 4 * 3;
        f.put(entry, &[0x0f, 1]);
        f.put(entry + 2, &0x3077u16.to_le_bytes());

        let w = read(&f, 0x1122_3344);
        assert_eq!(w.kind, SLOTS);
        assert_eq!(w.state, 6);
        assert_eq!(w.result, 1);
        let b = encode(&w);
        assert_eq!(b.len(), 208);
        assert_eq!(&b[0..4], b"FXOD");
        assert_eq!(u16::from_le_bytes([b[4], b[5]]), 3);
        assert_eq!(u16::from_le_bytes([b[6], b[7]]), 208);
        assert_eq!(u32::from_le_bytes([b[8], b[9], b[10], b[11]]), 0x1122_3344);
        assert_eq!((b[12], b[13], i16::from_le_bytes([b[14], b[15]])), (SLOTS, 2, 6));
        assert_eq!(b[44], 1, "result mirrors matched when state >= 4");
        assert!(b[45..104].iter().all(|&x| x == 0), "Bushido/Fury bytes stay 0 for Slots");

        // Slots header bytes 104..124
        assert_eq!(b[104], 3, "reel_kind");
        assert_eq!(b[105], 3, "bwakk_phase");
        assert_eq!(b[106], 3, "active_reel");
        assert_eq!(b[107], 1, "matched");
        assert_eq!(b[108], 1, "spin_visible");
        assert_eq!(b[109], 0, "spin_index");
        assert_eq!(b[110], 1, "spin_count");
        assert_eq!(b[111], 2, "step_state");
        assert_eq!(u16::from_le_bytes([b[112], b[113]]), 697, "magic_id");
        assert_eq!(i16::from_le_bytes([b[114], b[115]]), -140, "window_x");
        assert_eq!(i32::from_le_bytes([b[116], b[117], b[118], b[119]]), 0x3000, "max_vel");
        assert_eq!(b[120], 0x0f, "result_kind");
        assert_eq!(b[121], 1, "result_hits");
        assert_eq!(u16::from_le_bytes([b[122], b[123]]), 0x3077, "result_command");

        // Reel 0 at bytes 124..152
        assert_eq!(i32::from_le_bytes([b[124], b[125], b[126], b[127]]), -0x0001_8000);
        assert_eq!(i32::from_le_bytes([b[128], b[129], b[130], b[131]]), -0x0000_1234);
        assert_eq!(i32::from_le_bytes([b[132], b[133], b[134], b[135]]), -0x0002_0000);
        assert_eq!(b[136], 4, "reel_state");
        assert_eq!(b[137], 10, "strip_len");
        assert_eq!(i8::from_le_bytes([b[138]]), -3, "shimmer");
        // (-0x18000 >> 16) = -2; rem_euclid(10) = 8; (8 + 1) % 10 = 9 -> strip[9] = 10
        assert_eq!(b[139], 10, "center_symbol");
        assert_eq!(&b[140..150], &[0, 10, 1, 10, 2, 3, 7, 8, 9, 10]);
        assert_eq!(&b[150..152], &[0xff, 0xff]);

        // Reel 1 at bytes 152..180 and Reel 2 at bytes 180..208
        for (k, reel) in w.reels.iter().enumerate().skip(1) {
            let off = 124 + 28 * k;
            assert_eq!(i32::from_le_bytes([b[off], b[off + 1], b[off + 2], b[off + 3]]), reel.pos);
            assert_eq!(b[off + 12], reel.reel_state);
            assert_eq!(b[off + 13], 10);
            assert_eq!(i8::from_le_bytes([b[off + 14]]), reel.shimmer);
            assert_eq!(b[off + 15], reel.center_symbol);
            assert_eq!(&b[off + 16..off + 28], &reel.strip);
        }
    }

    #[test]
    fn slots_negative_pos_and_wraparound_center_symbol() {
        let f = slots_fixture(697, 0);
        let layout = slots_layout(697).unwrap();
        let spin = OVERLAY_BASE + layout.spins;
        // Strip 0 (len 8): [0, 1, 2, 3, 0, 1, 2, 3]
        // Strip 1 (len 8): [3, 3, 2, 2, 0, 0, 1, 1]
        // Strip 2 (len 8): [0, 0, 1, 1, 2, 2, 3, 3]
        for (pos, expected_idx) in [
            (0x0000_0000i32, 1usize),       // top=0 -> center=1
            (0x0007_0000, 0),               // top=7 -> center=(7+1)%8=0
            (0x0007_ffff, 0),               // top=7 -> center=0
            (-1, 0),                        // -1 >> 16 == -1 -> top=7 -> center=0
            (-0x0001_0000, 0),              // top=7 -> center=0
            (-0x0001_0001, 7),              // -0x10001 >> 16 == -2 -> top=6 -> center=7
            (-0x0002_0000, 7),              // top=6 -> center=7
            (-0x0008_0000, 1),              // top=0 -> center=1
            (i32::MIN, 1),                  // -32768 % 8 == 0 -> center=1
        ] {
            put_i32(&f, spin + 0x04, pos);
            put_i32(&f, spin + 0x1c + 0x04, pos);
            let w = read(&f, 1);
            assert_eq!(
                w.reels[0].center_symbol,
                w.reels[0].strip[expected_idx],
                "reel 0 pos={pos:#x} expected index {expected_idx}"
            );
            assert_eq!(
                w.reels[1].center_symbol,
                w.reels[1].strip[expected_idx],
                "reel 1 pos={pos:#x} expected index {expected_idx}"
            );
        }
        // Status Reels reel 0 (len 9) with negative wrap-around
        let f9 = slots_fixture(697, 2);
        put_i32(&f9, spin + 0x04, -0x0003_0000); // top = (-3).rem_euclid(9) = 6 -> center = 7 -> sym 9
        let w9 = read(&f9, 2);
        assert_eq!(w9.reels[0].center_symbol, 9);
    }

    #[test]
    fn slots_bad_handles_pointers_and_bounds_read_safely() {
        // Null, low garbage, and u32::MAX magic handles must refuse activation.
        for bad_handle in [0u32, 0x0000_1234, 0x0000_ffff, u32::MAX] {
            let f = slots_fixture(697, 0);
            put_u32(&f, MAGIC_FILE_HANDLE, bad_handle);
            assert_eq!(read(&f, 1).kind, NONE, "handle {bad_handle:#x}");
        }
        // Unmapped overlay memory (via Holes) reads zeros safely; bwakk_on=1 still reports
        // opening state without panicking, with empty strips (0xff).
        let f = slots_fixture(697, 0);
        let w = read(&Holes(&f, 0x0400_0000), 2);
        assert_eq!(w.kind, SLOTS);
        assert_eq!(w.state, 1);
        assert_eq!(w.spin_count, 0);
        for r in w.reels {
            assert_eq!(r.strip_len, 0);
            assert_eq!(r.center_symbol, 0xff);
            assert_eq!(r.strip, [0xff; SLOTS_STRIP_MAX]);
        }

        // Bad strip_ptr, bad syms_ptr, out-of-range strip_len, and clamped fields.
        let f = slots_fixture(697, 0);
        let layout = slots_layout(697).unwrap();
        let spin = OVERLAY_BASE + layout.spins;
        // Reel 0: low garbage strip_ptr
        put_u32(&f, spin, 0x0000_0400);
        // Reel 1: out-of-range strip_len (13)
        put_i32(&f, STRIP_BASE + 8, 13);
        // Reel 2: bad syms_ptr (u32::MAX)
        put_u32(&f, STRIP_BASE + 16 + 4, u32::MAX);
        // Extreme clamping values
        put_i32(&f, spin + 0x58, 100_000);
        put_u32(&f, spin + 0x64, 99);
        put_u32(&f, spin + 0x68, 99);
        put_i32(&f, OVERLAY_BASE + layout.spin_count, 99);
        put_i32(&f, OVERLAY_BASE + layout.cur_spin, -5);
        let w = read(&f, 3);
        assert_eq!(w.kind, SLOTS);
        assert_eq!(w.spin_count, 4);
        assert_eq!(w.spin_index, 0);
        assert_eq!(w.window_x, i16::MAX);
        assert_eq!(w.active_reel, 3);
        assert_eq!(w.step_state, 4);
        for (k, reel) in w.reels.iter().enumerate() {
            assert_eq!(reel.strip_len, 0, "reel {k} invalid strip ignored");
            assert_eq!(reel.center_symbol, 0xff);
            assert_eq!(reel.strip, [0xff; SLOTS_STRIP_MAX]);
        }

        // Negative strip_len and zero strip_len also ignored, shimmer clamped to -3..=3.
        let f = slots_fixture(697, 0);
        put_i32(&f, STRIP_BASE, 0);
        put_i32(&f, STRIP_BASE + 8, -4);
        put_i32(&f, spin + 0x38 + 0x14, 99);
        put_u32(&f, spin + 0x38 + 0x18, 99);
        let w = read(&f, 4);
        assert_eq!(w.reels[0].strip_len, 0);
        assert_eq!(w.reels[1].strip_len, 0);
        assert_eq!(w.reels[2].strip_len, 8);
        assert_eq!(w.reels[2].shimmer, 3);
        assert_eq!(w.reels[2].reel_state, 4);
    }

    #[test]
    fn slots_phase1_falls_back_to_wakka_actor_command_for_reel_kind() {
        let f = slots_fixture(697, 0);
        let layout = slots_layout(697).unwrap();
        put_u32(&f, OVERLAY_BASE + layout.bwakk_phase, 1);
        put_i32(&f, OVERLAY_BASE + layout.spin_count, 0);
        let chr_top = 0x0200_0000u32;
        put_u32(&f, CHR_TOP.sym, chr_top);
        let wakka_cmd = chr_top + WAKKA_ACTOR * ACTOR_SIZE + 0xf5c;
        for (cmd, expected_kind) in [
            (0x3074u16, 0u8),
            (0x3075, 1),
            (0x3076, 2),
            (0x3077, 3),
            (0x3000, 0),
        ] {
            f.put(wakka_cmd, &cmd.to_le_bytes());
            let w = read(&f, 10);
            assert_eq!(w.kind, SLOTS);
            assert_eq!(w.state, 1, "phase 1 is opening");
            assert_eq!(w.bwakk_phase, 1);
            assert_eq!(w.reel_kind, expected_kind, "cmd {cmd:#x}");
            assert_eq!(w.reels[0].center_symbol, 0xff);
        }
        // Null, low garbage, and u32::MAX chr_top fall back cleanly to 0 without dereferencing.
        for bad_ptr in [0u32, 0x0000_1234, 0x0000_ffff, u32::MAX] {
            f.put(
                bad_ptr.wrapping_add(WAKKA_ACTOR * ACTOR_SIZE + 0xf5c),
                &0x3075u16.to_le_bytes(),
            );
            put_u32(&f, CHR_TOP.sym, bad_ptr);
            assert_eq!(read(&f, 11).reel_kind, 0, "bad chr_top {bad_ptr:#x}");
        }
    }

    #[test]
    fn slots_stale_reel_entries_not_read_until_finishing_and_state_transitions() {
        let f = slots_fixture(697, 1);
        let layout = slots_layout(697).unwrap();
        let spin = OVERLAY_BASE + layout.spins;
        // Put stale previous-turn result in all four entries.
        for e in 0u32..4 {
            let entry = BTL_REEL_ENTRIES + 4 * e;
            f.put(entry, &[0x11, 12]);
            f.put(entry + 2, &0x30f7u16.to_le_bytes());
        }
        // While bwakk_phase < 3, result_* must stay 0 even when mgr_state == 2.
        put_u32(&f, spin + 0x70, 1); // matched = 1
        put_u32(&f, spin + 0x68, 0); // slide-in -> state 2
        let w = read(&f, 1);
        assert_eq!((w.state, w.result, w.result_kind, w.result_hits, w.result_command), (2, 0, 0, 0, 0));

        put_u32(&f, spin + 0x68, 1); // active/spinning -> state 3
        let w = read(&f, 2);
        assert_eq!((w.state, w.result, w.result_kind, w.result_hits, w.result_command), (3, 0, 0, 0, 0));

        put_u32(&f, spin + 0x68, 2); // result hold -> state 4, result mirrors matched, entries still gated
        let w = read(&f, 3);
        assert_eq!((w.state, w.result, w.result_kind, w.result_hits, w.result_command), (4, 1, 0, 0, 0));

        put_u32(&f, spin + 0x68, 3); // slide-out -> state 5
        let w = read(&f, 4);
        assert_eq!((w.state, w.result, w.result_kind), (5, 1, 0));

        // On the transition frame where reel_phases arm 1 sets mgr_state = 2 while
        // bwakk_phase is still 2, MsSetReelResult has not run yet: entries stay 0.
        put_u32(&f, OVERLAY_BASE + layout.mgr_state, 2);
        let w = read(&f, 5);
        assert_eq!((w.state, w.result, w.result_kind, w.result_hits, w.result_command), (6, 1, 0, 0, 0));

        // Once arm 2 runs MsSetReelResult and bwakk_phase advances to 3, g_BtlReelEntries[reel_kind] is read.
        put_u32(&f, OVERLAY_BASE + layout.bwakk_phase, 3);
        let w = read(&f, 6);
        assert_eq!((w.state, w.result, w.result_kind, w.result_hits, w.result_command), (6, 1, 0x11, 12, 0x30f7));

        // Still reads entries when bwakk_phase >= 3 regardless of mgr_state while bwakk_on == 1.
        put_u32(&f, OVERLAY_BASE + layout.mgr_state, 1);
        let w = read(&f, 7);
        assert_eq!((w.state, w.result_kind, w.result_hits, w.result_command), (6, 0x11, 12, 0x30f7));

        // Inactive when bwakk_on == 0 and bwakk_phase > 2 (even if bwakk_draw lingered).
        f.put(BWAKK_ON, &[0]);
        assert_eq!(read(&f, 8).kind, NONE);

        // Active via bwakk_draw == 1 && bwakk_phase <= 2 even if bwakk_on == 0.
        put_u32(&f, OVERLAY_BASE + layout.bwakk_phase, 2);
        assert_eq!(read(&f, 9).kind, SLOTS);

        // Inactive when both bwakk_on == 0 and bwakk_draw == 0.
        put_u32(&f, OVERLAY_BASE + layout.bwakk_draw, 0);
        assert_eq!(read(&f, 10).kind, NONE);

        // Inactive outside battle.
        let f = slots_fixture(697, 0);
        f.put(BATTLE_STATUS, &[0]);
        assert_eq!(read(&f, 11).kind, NONE);
    }

    #[test]
    fn slots_layout_b_phase1_fallback_result_gating_and_fadeout() {
        for magic_id in [698u32, 644] {
            let layout = slots_layout(magic_id).expect("Layout B");

            // (a) bwakk_phase == 1 falls back to CHR_TOP actor-4 +0xf5c (0x3074..=0x3077).
            let f = slots_fixture(magic_id, 0);
            put_u32(&f, OVERLAY_BASE + layout.bwakk_phase, 1);
            put_i32(&f, OVERLAY_BASE + layout.spin_count, 0);
            let chr_top = 0x0200_0000u32;
            put_u32(&f, CHR_TOP.sym, chr_top);
            let wakka_cmd = chr_top + WAKKA_ACTOR * ACTOR_SIZE + 0xf5c;
            for (cmd, expected_kind) in [
                (0x3074u16, 0u8),
                (0x3075, 1),
                (0x3076, 2),
                (0x3077, 3),
                (0x3073, 0),
                (0x3078, 0),
            ] {
                f.put(wakka_cmd, &cmd.to_le_bytes());
                let w = read(&f, 20);
                assert_eq!(w.kind, SLOTS, "Layout B magic {magic_id} cmd {cmd:#x}");
                assert_eq!(w.magic_id, u16::try_from(magic_id).unwrap());
                assert_eq!(w.bwakk_phase, 1);
                assert_eq!(w.state, 1);
                assert_eq!(w.reel_kind, expected_kind, "magic {magic_id} cmd {cmd:#x}");
                assert_eq!(w.reels[0].center_symbol, 0xff);
            }
            for bad_ptr in [0u32, 0x0000_0800, 0x0000_ffff, u32::MAX] {
                f.put(
                    bad_ptr.wrapping_add(WAKKA_ACTOR * ACTOR_SIZE + 0xf5c),
                    &0x3076u16.to_le_bytes(),
                );
                put_u32(&f, CHR_TOP.sym, bad_ptr);
                assert_eq!(read(&f, 21).reel_kind, 0, "magic {magic_id} bad chr_top {bad_ptr:#x}");
            }

            // (b) mgr_state == 2, bwakk_phase == 2 MUST NOT read stale g_BtlReelEntries.
            let f = slots_fixture(magic_id, 2);
            let spin = OVERLAY_BASE + layout.spins;
            for e in 0u32..4 {
                let entry = BTL_REEL_ENTRIES + 4 * e;
                let k = u8::try_from(0x0a + e).unwrap();
                let hits = u8::try_from(1 + e).unwrap();
                let cmd = u16::try_from(0x30f0 + e).unwrap();
                f.put(entry, &[k, hits]);
                f.put(entry + 2, &cmd.to_le_bytes());
            }
            put_u32(&f, spin + 0x68, 3);
            put_u32(&f, spin + 0x70, 1);
            put_u32(&f, OVERLAY_BASE + layout.mgr_state, 2);
            put_u32(&f, OVERLAY_BASE + layout.bwakk_phase, 2);
            let w = read(&f, 22);
            assert_eq!(w.kind, SLOTS, "magic {magic_id}");
            assert_eq!(w.magic_id, u16::try_from(magic_id).unwrap());
            assert_eq!(w.bwakk_phase, 2);
            assert_eq!(w.state, 6);
            assert_eq!(w.result, 1);
            assert_eq!(
                (w.result_kind, w.result_hits, w.result_command),
                (0, 0, 0),
                "magic {magic_id}: mgr_state=2 with bwakk_phase=2 must not leak stale g_BtlReelEntries"
            );

            // (c) bwakk_phase == 3 DOES read g_BtlReelEntries[reel_kind].
            put_u32(&f, OVERLAY_BASE + layout.bwakk_phase, 3);
            let w = read(&f, 23);
            assert_eq!(w.kind, SLOTS, "magic {magic_id}");
            assert_eq!(w.bwakk_phase, 3);
            assert_eq!(w.state, 6);
            assert_eq!(
                (w.result_kind, w.result_hits, w.result_command),
                (0x0c, 3, 0x30f2),
                "magic {magic_id}: bwakk_phase=3 reads g_BtlReelEntries[2]"
            );

            // (d) bwakk_on == 0 && bwakk_draw == 1 fade-out state (SLOTS_FADEOUT).
            let f = slots_fixture(magic_id, 1);
            let spin = OVERLAY_BASE + layout.spins;
            f.put(BWAKK_ON, &[0]);
            put_u32(&f, OVERLAY_BASE + layout.bwakk_draw, 1);
            put_u32(&f, OVERLAY_BASE + layout.bwakk_phase, 2);
            put_u32(&f, OVERLAY_BASE + layout.mgr_state, 1);
            put_u32(&f, spin + 0x68, 3); // slide-out / fade-out
            put_u32(&f, spin + 0x70, 1);
            let w = read(&f, 24);
            assert_eq!(w.kind, SLOTS, "magic {magic_id} fade-out active while bwakk_draw=1, phase<=2");
            assert_eq!(w.magic_id, u16::try_from(magic_id).unwrap());
            assert_eq!((w.bwakk_phase, w.step_state, w.state, w.result), (2, 3, 5, 1));
            assert_eq!((w.result_kind, w.result_hits, w.result_command), (0, 0, 0));

            // Teardown past phase 2 closes even if bwakk_draw is still 1.
            put_u32(&f, OVERLAY_BASE + layout.bwakk_phase, 3);
            assert_eq!(read(&f, 25).kind, NONE, "magic {magic_id} closed once bwakk_phase > 2");
        }
    }

    #[test]
    fn slots_multi_spin_reads_cur_spin_record() {
        for magic_id in [697u32, 698] {
            let layout = slots_layout(magic_id).expect("valid Slots layout");
            let f = slots_fixture(magic_id, 0);

            // Configure 2 spins: spin 0 is Element (reel_kind 0), spin 1 is Status (reel_kind 2).
            put_i32(&f, OVERLAY_BASE + layout.spin_count, 2);
            put_i32(&f, OVERLAY_BASE + layout.cur_spin, 1);
            put_u32(&f, OVERLAY_BASE + layout.kinds, 0);
            put_u32(&f, OVERLAY_BASE + layout.kinds + 4, 2);

            // Give spin 0 obviously different metadata so reading index 0 would fail assertions.
            let spin0 = OVERLAY_BASE + layout.spins;
            put_i32(&f, spin0 + 0x54, 0x0000_2000);
            put_i32(&f, spin0 + 0x58, 0x00a2);
            put_u32(&f, spin0 + 0x64, 0);
            put_u32(&f, spin0 + 0x68, 4);
            put_u32(&f, spin0 + 0x70, 1);
            put_u32(&f, spin0 + 0x74, 0);

            // Populate spin 1 at spins + 0x78 with Status strips and distinct live reel values.
            let spin1 = spin0 + 0x78;
            let status_strips: [&[u8]; 3] = [
                &[7, 7, 7, 8, 8, 8, 9, 9, 9],
                &[8, 8, 9, 9, 7, 7],
                &[9, 9, 7, 7, 8, 8],
            ];
            let strip1_base = STRIP_BASE + 0x400;
            for (k, syms) in status_strips.iter().enumerate() {
                let k_u32 = u32::try_from(k).unwrap();
                let hdr = strip1_base + k_u32 * 8;
                let buf = strip1_base + 0x100 + k_u32 * 16;
                put_strip(&f, hdr, buf, syms);
                let r = spin1 + 0x1c * k_u32;
                put_u32(&f, r, hdr);
                // Reel 0: pos = 4<<16 -> top=4, center=5 -> strip[5]=8
                // Reel 1: pos = 5<<16 -> top=5, center=0 -> strip[0]=8
                // Reel 2: pos = 2<<16 -> top=2, center=3 -> strip[3]=7
                let pos = [4i32 << 16, 5 << 16, 2 << 16][k];
                let vel = [0i32, 0x0000_2800, 0x0000_3400][k];
                let stop_pos = [4i32 << 16, 0, 3 << 16][k];
                let shimmer = [0i32, 2, -2][k];
                let rstate = [0u32, 3, 2][k];
                put_i32(&f, r + 0x04, pos);
                put_i32(&f, r + 0x08, vel);
                put_i32(&f, r + 0x10, stop_pos);
                put_i32(&f, r + 0x14, shimmer);
                put_u32(&f, r + 0x18, rstate);
            }
            put_i32(&f, spin1 + 0x54, 0x0000_3800);
            put_i32(&f, spin1 + 0x58, 0x0084);
            put_u32(&f, spin1 + 0x64, 2);
            put_u32(&f, spin1 + 0x68, 1);
            put_u32(&f, spin1 + 0x70, 0);
            put_u32(&f, spin1 + 0x74, 1);

            let w = read(&f, 30);
            assert_eq!(w.kind, SLOTS, "magic {magic_id}");
            assert_eq!(w.spin_count, 2);
            assert_eq!(w.spin_index, 1);
            assert_eq!(w.reel_kind, 2, "must read kinds[1]");
            assert_eq!(w.max_vel, 0x0000_3800);
            assert_eq!(w.window_x, 0x0084);
            assert_eq!(w.active_reel, 2);
            assert_eq!(w.step_state, 1);
            assert_eq!(w.matched, 0);
            assert_eq!(w.spin_visible, 1);
            assert_eq!(w.state, 3);
            assert_eq!(w.reels[0].strip_len, 9);
            assert_eq!(w.reels[1].strip_len, 6);
            assert_eq!(w.reels[2].strip_len, 6);
            assert_eq!(&w.reels[0].strip[..9], status_strips[0]);
            assert_eq!(&w.reels[1].strip[..6], status_strips[1]);
            assert_eq!(&w.reels[2].strip[..6], status_strips[2]);
            assert_eq!(
                [w.reels[0].center_symbol, w.reels[1].center_symbol, w.reels[2].center_symbol],
                [8, 8, 7]
            );
            assert_eq!((w.reels[0].pos, w.reels[1].vel, w.reels[2].stop_pos), (4 << 16, 0x2800, 3 << 16));
            assert_eq!((w.reels[1].shimmer, w.reels[2].shimmer), (2, -2));
            assert_eq!((w.reels[0].reel_state, w.reels[1].reel_state, w.reels[2].reel_state), (0, 3, 2));

            // Post-increment cur_spin == spin_count clamps to the last spin record (1).
            put_i32(&f, OVERLAY_BASE + layout.cur_spin, 2);
            let w_clamped = read(&f, 31);
            assert_eq!((w_clamped.spin_index, w_clamped.reel_kind, w_clamped.window_x), (1, 2, 0x0084));
        }
    }

    #[test]
    fn unlock_wakka_reels_is_gated_on_self_check_and_sets_shared_command_bits() {
        let f = Fake::default();
        // Pre-seed unrelated bits in word 1 (`0x0113_07fe`: bits 0, 1, 9) to confirm OR preserves them.
        let word1_addr = SHARED_COMMANDS.sym + 2;
        f.put(word1_addr, &0x0203u16.to_le_bytes());

        let mut mem = Overlay::new(&f);
        let err = unlock_wakka_reels_for_self_check(&mut mem, false).expect_err("must refuse");
        assert!(err.contains("refused"), "{err}");
        assert_eq!(mem.read::<u16>(word1_addr), 0x0203, "no writes when refused");

        let ok = unlock_wakka_reels_for_self_check(&mut mem, true).expect("allowed in self-check");
        assert!(ok.contains("0x3074..=0x3077"), "{ok}");
        assert_eq!(
            mem.read::<u16>(word1_addr),
            0x0203 | 0x00f0,
            "bits 4..=7 set in SHARED_COMMANDS word 1 while preserving existing bits"
        );
        for cmd in 0x3074u32..=0x3077 {
            assert_eq!(
                ffx_battle::save::bridge::ms_get_save_command(&mut mem, 4, cmd),
                1,
                "Wakka command {cmd:#x} unlocked"
            );
        }
        assert_eq!(ffx_battle::save::bridge::ms_get_save_command(&mut mem, 4, 0x3073), 0);
        assert_eq!(ffx_battle::save::bridge::ms_get_save_command(&mut mem, 4, 0x3078), 0);
        assert_eq!(ffx_battle::save::bridge::ms_get_save_command(&mut mem, 4, 0x3079), 1);
    }
}
