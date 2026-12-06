// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B70, click-to-move): read-only Atel talkable target inspection.

//! Reads the currently talkable workers from the active Atel control work
//! (`g_ScriptContext`), following the game's own talk checks
//! (`Atel_CheckTouchTalk_00866980`, `Atel_CheckLineTouch_008684b0`,
//! `Atel_CheckBoxTrigger_00866cc0` in `ffx-script`).
//!
//! Purely read-only and called only on demand (zero cost at idle or when
//! click-to-move is not querying hover/click targets).

use ffx_bridge::Mem;
use ffx_script::vm::{Classes, ctrl, worker, worker_offset};

/// `g_ScriptContext` (`u32` pointer to the current ctrl work).
pub const SCRIPT_CONTEXT: u32 = 0x0132_6b28;
/// `g_ChrCount` (`i32`) and `g_ChrArray` (`u32` base pointer).
pub const CHR_COUNT: u32 = 0x023c_44e0;
pub const CHR_ARRAY: u32 = 0x023c_44e4;
/// Character record size (`ffx_chara::layout::SIZE`).
pub const CHR_SIZE: u32 = 0x880;
/// Maximum slots checked in `g_ChrArray` (matches `ffx-state`).
const MAX_SLOTS: u32 = 256;
/// Maximum workers scanned per ctrl work.
const MAX_WORKERS: u32 = 256;

/// Ctrl work flag bits: bit 0 in use, bit 1 player control, bit 5 event active.
const CTRL_IN_USE: u8 = 0x01;
const CTRL_CONTROL: u8 = 0x02;
/// `ctrl + 0x1f0`: player talk radius bonus (`f32`).
const CTRL_TALK_BONUS: u32 = 0x1f0;

/// Worker flags: `+0xaa` character-bound (`u8`), `+0xab` trigger mask (`u8`, bit 0 = talk).
const WORKER_BOUND: u32 = 0xaa;
const WORKER_TRIGGERS: u32 = 0xab;

/// Position block offsets (shared by worker types 1, 2, 3 at `worker + 0x558`).
const MV_HEIGHT_BAND_TRIG: u32 = 0x1c;
const MV_HEIGHT_BAND_ACTOR: u32 = 0x2c;
const MV_AUX0: u32 = 0x30;
const MV_AUX1: u32 = 0x34;
const MV_AUX2: u32 = 0x38;
const MV_ANGLE_TOL: u32 = 0x3c;
const MV_TALK_RANGE: u32 = 0x40;

/// One currently talkable Atel worker (C ABI, `native/include/ffx_unity_talk.h`).
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct TalkTarget {
    /// Worker index (`worker + 0x2e`).
    pub worker_id: u16,
    /// Worker type: 1 = Actor, 2 = LineTrigger, 3 = BoxTrigger.
    pub worker_type: u8,
    pub _pad: u8,
    /// Slot in `g_ChrArray` (`Actor.Slot`), or -1 when not bound to a character slot.
    pub actor_slot: i32,
    /// Primary position in field space (`x, y, z`; y down).
    pub pos: [f32; 3],
    /// Secondary geometry in field space:
    /// - type 2 (LineTrigger): endpoint Q `(qx, qy, qz)`
    /// - type 3 (BoxTrigger): `(half_x, yaw_rad, half_z)`
    /// - type 1 (Actor): zeros.
    pub aux: [f32; 3],
    /// Combined talk reach (`ctrl + 0x1f0 + move + 0x40`).
    pub reach: f32,
    /// Height band (`move + 0x2c` for type 1: <0 means 3D sphere; `move + 0x1c` for types 2/3: <=0 means any height).
    pub height_band: f32,
    /// Facing tolerance in radians (`move + 0x3c`, `Math_FacingWithin`).
    pub angle_tol: f32,
}

/// Safe mapped-memory reader trait so both live `Arena` and unit-test `VecMem` share one parser.
pub trait SafeRead {
    fn read_checked<T: ffx_bridge::Value>(&self, at: u32) -> Option<T>;
}

impl<M: Mem> SafeRead for (&M, u32, u32) {
    fn read_checked<T: ffx_bridge::Value>(&self, at: u32) -> Option<T> {
        let size = u32::try_from(std::mem::size_of::<T>()).ok()?;
        let end = at.checked_add(size)?;
        if at >= self.1 && end <= self.2 {
            Some(self.0.read(at))
        } else {
            None
        }
    }
}

fn slot_of(handle: u32, chr_base: u32, chr_count: u32) -> i32 {
    if handle == 0 || chr_base == 0 || chr_count == 0 || handle < chr_base {
        return -1;
    }
    let delta = handle - chr_base;
    if !delta.is_multiple_of(CHR_SIZE) {
        return -1;
    }
    let slot = delta / CHR_SIZE;
    if slot < chr_count {
        i32::try_from(slot).unwrap_or(-1)
    } else {
        -1
    }
}

fn finite3(v: [f32; 3]) -> bool {
    v[0].is_finite() && v[1].is_finite() && v[2].is_finite()
}

/// Collects every active talkable worker in the current Atel ctrl work into `out`.
/// Returns the total number of talkable targets found (clamped to `out.len()` when writing).
pub fn collect<R: SafeRead>(r: &R, out: &mut [TalkTarget]) -> usize {
    let Some(ctx) = r.read_checked::<u32>(SCRIPT_CONTEXT) else {
        return 0;
    };
    if ctx == 0 {
        return 0;
    }
    let Some(ctx_flags) = r.read_checked::<u8>(ctx + ctrl::FLAGS) else {
        return 0;
    };
    if ctx_flags & CTRL_IN_USE == 0 || ctx_flags & CTRL_CONTROL == 0 {
        return 0;
    }
    let (Some(top_id), Some(actors), Some(c5b8), Some(c558), Some(c2e8), Some(work_base)) = (
        r.read_checked::<u16>(ctx + ctrl::TOP_ID),
        r.read_checked::<u16>(ctx + ctrl::ACTORS),
        r.read_checked::<u16>(ctx + ctrl::CLASS_5B8),
        r.read_checked::<u16>(ctx + ctrl::CLASS_558),
        r.read_checked::<u16>(ctx + ctrl::CLASS_2E8),
        r.read_checked::<u32>(ctx + ctrl::WORK),
    ) else {
        return 0;
    };
    if work_base == 0 || actors == 0 {
        return 0;
    }
    let bonus = r.read_checked::<f32>(ctx + CTRL_TALK_BONUS).unwrap_or(0.0);
    if !bonus.is_finite() {
        return 0;
    }
    let chr_base = r.read_checked::<u32>(CHR_ARRAY).unwrap_or(0);
    let chr_count = r
        .read_checked::<i32>(CHR_COUNT)
        .and_then(|c| u32::try_from(c).ok())
        .unwrap_or(0)
        .min(MAX_SLOTS);
    let classes = Classes {
        actors,
        c5b8,
        c558,
        c2e8,
    };
    let limit = u32::from(actors).min(MAX_WORKERS);
    let mut written = 0usize;
    for i in 0..limit {
        let off = worker_offset(i.cast_signed(), classes);
        let Some(w) = work_base.checked_add(off) else {
            continue;
        };
        let Some(triggers) = r.read_checked::<u8>(w + WORKER_TRIGGERS) else {
            continue;
        };
        if triggers & 1 == 0 {
            continue;
        }
        let Some(header) = r.read_checked::<u32>(w + worker::HEADER) else {
            continue;
        };
        if header == 0 {
            continue;
        }
        let Some(wtype) = r.read_checked::<u8>(header) else {
            continue;
        };
        if !matches!(wtype, 1..=3) {
            continue;
        }
        let Some(worker_id) = r.read_checked::<u16>(w + worker::ID) else {
            continue;
        };
        if worker_id == top_id {
            continue;
        }
        let Some(mv) = w.checked_add(worker::POS) else {
            continue;
        };
        let (Some(px), Some(py), Some(pz)) = (
            r.read_checked::<f32>(mv),
            r.read_checked::<f32>(mv + 4),
            r.read_checked::<f32>(mv + 8),
        ) else {
            continue;
        };
        let pos = [px, py, pz];
        let (Some(range), Some(tol)) = (
            r.read_checked::<f32>(mv + MV_TALK_RANGE),
            r.read_checked::<f32>(mv + MV_ANGLE_TOL),
        ) else {
            continue;
        };
        let reach = bonus + range;
        if !finite3(pos) || !reach.is_finite() || !tol.is_finite() || reach <= 0.0 {
            continue;
        }
        let (actor_slot, aux, height_band) = match wtype {
            1 => {
                // Exact Atel_CheckTouchTalk_00866980 eligibility checks.
                let Some(bound) = r.read_checked::<u8>(w + WORKER_BOUND) else {
                    continue;
                };
                if bound != 1 {
                    continue;
                }
                let (Some(flags), Some(flags2)) = (
                    r.read_checked::<u16>(w + worker::FLAGS),
                    r.read_checked::<u16>(w + worker::FLAGS2),
                ) else {
                    continue;
                };
                if flags & 0x20 != 0 || flags & 0x200 != 0 || flags2 & 8 != 0 {
                    continue;
                }
                let Some(band) = r.read_checked::<f32>(mv + MV_HEIGHT_BAND_ACTOR) else {
                    continue;
                };
                if !band.is_finite() {
                    continue;
                }
                let handle = r.read_checked::<u32>(w + worker::CHAR_HANDLE).unwrap_or(0);
                (slot_of(handle, chr_base, chr_count), [0.0; 3], band)
            }
            2 | 3 => {
                let (Some(a0), Some(a1), Some(a2), Some(band)) = (
                    r.read_checked::<f32>(mv + MV_AUX0),
                    r.read_checked::<f32>(mv + MV_AUX1),
                    r.read_checked::<f32>(mv + MV_AUX2),
                    r.read_checked::<f32>(mv + MV_HEIGHT_BAND_TRIG),
                ) else {
                    continue;
                };
                let aux = [a0, a1, a2];
                if !finite3(aux) || !band.is_finite() {
                    continue;
                }
                (-1, aux, band)
            }
            _ => continue,
        };
        if written < out.len() {
            out[written] = TalkTarget {
                worker_id,
                worker_type: wtype,
                _pad: 0,
                actor_slot,
                pos,
                aux,
                reach,
                height_band,
                angle_tol: tol,
            };
        }
        written += 1;
    }
    written
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_bridge::VecMem;

    const BASE: u32 = 0x0132_0000;
    const END: u32 = 0x0240_0000;
    const CTRL0: u32 = 0x0132_5ba0;
    const WORK: u32 = 0x0140_0000;
    const HDRS: u32 = 0x0142_0000;
    const CHRS: u32 = 0x023d_0000;

    fn make_mem() -> VecMem {
        let mut m = VecMem::new(BASE, (END - BASE) as usize);
        m.write(SCRIPT_CONTEXT, CTRL0);
        m.write(CTRL0 + ctrl::FLAGS, CTRL_IN_USE | CTRL_CONTROL);
        m.write(CTRL0 + ctrl::TOP_ID, 0u16);
        m.write(CTRL0 + ctrl::ACTORS, 4u16);
        m.write(CTRL0 + ctrl::WORK, WORK);
        m.write(CTRL0 + CTRL_TALK_BONUS, 6.0f32);
        m.write(CHR_ARRAY, CHRS);
        m.write(CHR_COUNT, 16i32);
        m
    }

    #[allow(clippy::too_many_arguments)]
    fn write_worker(
        m: &mut VecMem,
        index: u32,
        wtype: u8,
        talk_on: bool,
        bound: u8,
        chr_slot: Option<u32>,
        pos: [f32; 3],
        aux: [f32; 3],
        range: f32,
        band: f32,
        tol: f32,
    ) {
        let w = WORK + index * 0xb58;
        let hdr = HDRS + index * 0x10;
        m.write(hdr, wtype);
        m.write(w + worker::HEADER, hdr);
        m.write(w + worker::ID, index as u16);
        m.write(w + WORKER_BOUND, bound);
        m.write(w + WORKER_TRIGGERS, u8::from(talk_on));
        if let Some(slot) = chr_slot {
            m.write(w + worker::CHAR_HANDLE, CHRS + slot * CHR_SIZE);
        }
        let mv = w + worker::POS;
        m.write(mv, pos[0]);
        m.write(mv + 4, pos[1]);
        m.write(mv + 8, pos[2]);
        m.write(mv + MV_AUX0, aux[0]);
        m.write(mv + MV_AUX1, aux[1]);
        m.write(mv + MV_AUX2, aux[2]);
        m.write(mv + MV_TALK_RANGE, range);
        m.write(mv + MV_ANGLE_TOL, tol);
        if wtype == 1 {
            m.write(mv + MV_HEIGHT_BAND_ACTOR, band);
        } else {
            m.write(mv + MV_HEIGHT_BAND_TRIG, band);
        }
    }

    #[test]
    fn collects_actor_line_and_box_talk_targets_and_skips_player_and_hidden() {
        let mut m = make_mem();
        // worker 0: player (skipped even with talk flag)
        write_worker(&mut m, 0, 1, true, 1, Some(0), [0.0; 3], [0.0; 3], 10.0, 20.0, 1.0);
        // worker 1: talkable NPC at slot 3
        write_worker(
            &mut m,
            1,
            1,
            true,
            1,
            Some(3),
            [10.0, -2.0, 30.0],
            [0.0; 3],
            12.0,
            25.0,
            0.8,
        );
        // worker 2: hidden NPC (flags bit 0x20 set -> skipped)
        write_worker(&mut m, 2, 1, true, 1, Some(4), [50.0, 0.0, 0.0], [0.0; 3], 12.0, 25.0, 0.8);
        m.write(WORK + 2 * 0xb58 + worker::FLAGS, 0x20u16);
        // worker 3: talkable box trigger (e.g. sign/examine)
        write_worker(
            &mut m,
            3,
            3,
            true,
            0,
            None,
            [-15.0, 0.0, 22.0],
            [8.0, 0.5, 10.0],
            5.0,
            15.0,
            1.2,
        );

        let reader = (&m, BASE, END);
        let mut out = [TalkTarget::default(); 8];
        let n = collect(&reader, &mut out);
        assert_eq!(n, 2);
        assert_eq!(out[0].worker_id, 1);
        assert_eq!(out[0].worker_type, 1);
        assert_eq!(out[0].actor_slot, 3);
        assert_eq!(out[0].pos, [10.0, -2.0, 30.0]);
        assert!((out[0].reach - 18.0).abs() < 1e-5);
        assert!((out[0].height_band - 25.0).abs() < 1e-5);

        assert_eq!(out[1].worker_id, 3);
        assert_eq!(out[1].worker_type, 3);
        assert_eq!(out[1].actor_slot, -1);
        assert_eq!(out[1].aux, [8.0, 0.5, 10.0]);
        assert!((out[1].reach - 11.0).abs() < 1e-5);
    }

    #[test]
    fn returns_empty_without_player_control() {
        let mut m = make_mem();
        write_worker(&mut m, 1, 1, true, 1, Some(1), [1.0, 2.0, 3.0], [0.0; 3], 10.0, 20.0, 1.0);
        m.write(CTRL0 + ctrl::FLAGS, CTRL_IN_USE); // no CTRL_CONTROL
        let reader = (&m, BASE, END);
        let mut out = [TalkTarget::default(); 4];
        assert_eq!(collect(&reader, &mut out), 0);
    }
}
