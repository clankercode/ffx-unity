// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B289, arena-ui).

//! Read-only update-boundary observer for FFX's `sa_menu` / Help menu slot
//! (`TkMenuCtrlHelp`, slot `0xb`, `MainMask` bit 11 = `0x800`), which runs the
//! Monster Arena screens (`SA_MENU_SBIN == 8`, `mon_boku`: both the pre-unlock
//! capture list and the post-unlock Area / Species Conquest / Original fight
//! screens), as well as Triangle › Help (`sbin == 5`) and Sphere Monitor
//! (`sbin == 11`).
//!
//! Runs on the game thread at the update boundary only while bit 11 of
//! `g_TkMenuMainActiveMask` (`0x018408ec`) is set; lock-free and allocation-free
//! otherwise. Never mutates guest memory: all text expansion (`MsgExpandCodes`,
//! `MenuTextCode`, `MenuRecordCondition`) executes on a private copy-on-write
//! [`Overlay`].

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::read::bridge::MONSTER_TEXTS;
use ffx_battle::save::bridge::{
    ms_get_gil, ms_get_monster_capture, ms_get_save_battle_count, ms_get_save_event_flag,
    ms_get_save_item_num, ms_get_save_ply_join, ms_important_get,
};
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;
use ffx_kernel::bridge::excel_data;
use ffx_system::msg::bridge as sa_msg;
use ffx_system::tolib::bridge as to;

use crate::arena_captures::UNLOCK_QUEST_ADDR;
use crate::battle::{Overlay, Source};

/// `g_TkMenuMainActiveMask` (`0x018408ec`), slot `0xb` (bit 11 = `0x800`).
const MENU_MAIN_MASK: u32 = 0x0184_08ec;
const MENU_SLOTS: u32 = 0x0184_0888;
pub const SLOT_HELP: u32 = 0xb;
pub const HELP_MASK: u32 = 1u32 << SLOT_HELP;

/// `TkMenuCtrlHelp` requested mode (`0x0186a234`).
const HELP_MODE: u32 = 0x0186_a234;
/// `sa_menu` globals (`ffx-sg/src/state.rs` and `help.rs`).
const SA_MENU_SBIN: u32 = 0x00c4_16c0;
const SA_MENU_SPS2_BLOCK: u32 = 0x0112_a034;
const ML_LISTS: u32 = 0x0112_a01c;
const ML_TEXTS: u32 = 0x0112_a024;
const ML_OUT: u32 = 0x0112_a02c;
const ML_BUSY: u32 = 0x0112_a038;
const ML_BASE: u32 = 0x0112_a03c;
const ML_TEXT_BASE: u32 = 0x0112_a040;
const ML_IS_TARGET: u32 = 0x0112_a078;
const ML_COUNT: u32 = 0x0112_a080;
const ML_TARGET: u32 = 0x0112_a084;
const ML_CURRENT: u32 = 0x0112_a088;
const ML_SLOTS: u32 = 0x0112_a0a4;
const DIGIT_MODE: u32 = 0x0112_a06c;
const DIGIT_VALUE: u32 = 0x0112_a070;
const DIGIT_COLOUR: u32 = 0x0112_a074;
/// `SaveFields.StoryProgress` (`AtelGetScenarioFlag`, `SAVE_DATA + 0x0bec`).
const SAVE_SCENARIO: u32 = 0x0112_d67c;
/// `SaveFields.SphereMonitor` (`AtelGetSphereMonitor`, `SAVE_DATA + 0x00ea`).
const SAVE_SPHERE_MONITOR: u32 = 0x0112_cb7a;

/// Known `SA_MENU_SBIN` screen identifiers.
#[allow(dead_code)]
pub const SBIN_HELP: u32 = 5;
pub const SBIN_MONSTER_ARENA: u32 = 8;
pub const SBIN_SPHERE_MONITOR: u32 = 11;

/// Size of one `sa_menu` record (`0x138` bytes).
const RECORD_BYTES: u32 = 0x138;
const MAX_RECORDS_PER_PAGE: usize = 256;
const MAX_TEXT_BYTES: usize = 4096;

/// Private scratch addresses in the copy-on-write [`Overlay`] (never read from guest).
const SCRATCH_OUT: u32 = 0xffff_8000;
const SCRATCH_FLAG: u32 = 0xffff_c000;
const SCRATCH_EXPAND: u32 = 0xffff_c010;
const SCRATCH_PIC_W: u32 = 0xffff_c040;
const SCRATCH_PIC_H: u32 = 0xffff_c044;

/// Wire constants (`native/include/ffx_unity_arena.h`).
pub const MAGIC: [u8; 4] = *b"FXAR";
pub const VERSION: u16 = 1;
pub const HEADER_BYTES: usize = 48;
pub const ITEM_PREFIX_BYTES: usize = 40;

/// Header flags (`ffx_unity_arena.h`).
pub const FLAG_OPEN: u16 = 0x01;
pub const FLAG_READY: u16 = 0x02;
pub const FLAG_BUSY: u16 = 0x04;
pub const FLAG_DIALOG_OPEN: u16 = 0x08;
pub const FLAG_ARENA_UNLOCKED: u16 = 0x10;
pub const FLAG_IS_MONSTER_ARENA: u16 = 0x20;
pub const FLAG_TARGET_CAN_BACK: u16 = 0x40;
pub const FLAG_TARGET_CAN_EXIT: u16 = 0x80;
pub const FLAG_TARGET_HAS_PREV: u16 = 0x100;
pub const FLAG_TARGET_HAS_NEXT: u16 = 0x200;

/// Per-item flags (`ffx_unity_arena.h`).
pub const REC_IS_TARGET: u8 = 0x01;
pub const REC_FOCUSABLE: u8 = 0x02;
pub const REC_HAS_FRAME: u8 = 0x04;
pub const REC_HAS_DIGIT: u8 = 0x08;
pub const REC_DIGIT_GOLD: u8 = 0x10;
pub const REC_FROM_DIALOG: u8 = 0x20;
pub const REC_DIMMED: u8 = 0x40;
pub const REC_CAN_EXIT: u8 = 0x80;

/// Navigation link sentinel: target lies on another page (`ML_LISTS` != `ML_CURRENT`).
pub const NAV_OTHER_PAGE: i16 = -2;
/// Navigation link sentinel: no link in this direction.
pub const NAV_NONE: i16 = -1;

/// One visible record on the active `sa_menu` page.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ArenaItem {
    pub rec_index: u16,
    pub kind: u8,
    pub flags: u8,
    pub x: i16,
    pub y: i16,
    pub base_x: i16,
    pub base_y: i16,
    pub digit_mode: u8,
    pub capture_index: i16,
    pub digit_value: i32,
    pub monster_id: i16,
    /// `0=U, 1=D, 2=L, 3=R, 4=Confirm(0x20), 5=Sq, 6=Tr, 7=Cancel(0x40)`.
    pub nav: [i16; 8],
    pub text: Vec<u8>,
}

/// Complete read-only snapshot of an active `sa_menu` screen.
#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct ArenaState {
    pub update: u32,
    pub flags: u16,
    pub sbin: u32,
    pub gil: u32,
    pub page: u32,
    pub page_count: u32,
    pub target_rec: i16,
    pub ctrl_state: u32,
    pub mode: u32,
    pub unlock_quest: u8,
    pub event_bits: u8,
    pub items: Vec<ArenaItem>,
}

/// Metadata recorded while evaluating a single record's getters.
#[derive(Default)]
struct EvalTrace {
    capture_index: i16,
    monster_id: i16,
}

impl EvalTrace {
    fn new() -> Self {
        Self {
            capture_index: -1,
            monster_id: -1,
        }
    }
}

/// Dispatches a `SCRIPT_GETTERS` function address purely read-only on `mem`.
/// Side-effecting or input-polling getters return 0 so observation never mutates
/// state or triggers actions.
fn eval_getter<M: Mem>(mem: &mut M, func: u32, arg: u32, trace: &mut EvalTrace) -> u32 {
    let sym = func.wrapping_sub(mem.image_base()).wrapping_add(ffx_bridge::IMAGE_BASE);
    match sym {
        // [1] MsGetSaveBattleCount
        0x0077_2310 => ms_get_save_battle_count(mem),
        // [5] KernelGetSaveItemNum
        0x0077_24c0 => ms_get_save_item_num(mem, arg),
        // [6] KernelImportantGet
        0x0077_24f0 => ms_important_get(mem, arg),
        // [7] MsGetGIL
        0x0077_2550 => ms_get_gil(mem),
        // [8] KernelEventByte
        0x0077_25b0 => to::kernel_event_byte(mem, arg, |m, f, _| {
            if f == 0x0078_5250 {
                ms_get_save_event_flag(m)
            } else {
                0
            }
        }),
        // [9] KernelEventBit
        0x0077_2620 => to::kernel_event_bit(mem, arg, |m, f, _| {
            if f == 0x0078_5250 {
                ms_get_save_event_flag(m)
            } else {
                0
            }
        }),
        // [10] AtelGetScenarioFlag
        0x0077_26d0 => u32::from(mem.read::<u16>(mem.rebase(SAVE_SCENARIO))),
        // [11] AtelGetSphereMonitor
        0x0077_2730 => u32::from(mem.read::<u16>(mem.rebase(SAVE_SPHERE_MONITOR))),
        // [12] KernelMonsterCapture
        0x0077_2790 => {
            if let Ok(idx) = i16::try_from(arg) {
                trace.capture_index = idx;
            }
            ms_get_monster_capture(mem, arg)
        }
        // [58] GetGlobal_0112a078 (ML_IS_TARGET)
        0x0077_29d0 => mem.read::<u32>(mem.rebase(ML_IS_TARGET)),
        // [103] PadButtonBit6, [284] PadButtonBit5, [285] PadShoulderHeld -> never act during read
        0x0077_2970 | 0x0077_2800 | 0x0077_2860 => 0,
        // [251] KernelSlotWord194 (battle fee in Gil)
        0x0077_2dc0 => {
            if let Ok(mid) = i16::try_from(arg) {
                trace.monster_id = mid;
            }
            let table: u32 = mem.read(mem.rebase(SA_MENU_SPS2_BLOCK));
            if arg == 0xf9 {
                0x1f40
            } else if table == 0 {
                0
            } else {
                to::kernel_slot_word_194(mem, arg)
            }
        }
        // [252] KernelGilAfter
        0x0077_2e40 => {
            let table: u32 = mem.read(mem.rebase(SA_MENU_SPS2_BLOCK));
            if table == 0 {
                0
            } else {
                to::kernel_gil_after(mem, arg, |m, f, _| {
                    if f == 0x0078_4e80 { ms_get_gil(m) } else { 0 }
                })
            }
        }
        // [286] KernelJoined
        0x0077_2900 => u32::from(ms_get_save_ply_join(mem, arg) == 1),
        // [310] KernelSlotMonsterName_198 -> read monster name directly from kernel text tables
        0x0077_3780 => {
            if let Ok(mid) = i16::try_from(arg) {
                trace.monster_id = mid;
            }
            resolve_monster_name_ptr(mem, arg)
        }
        _ => 0,
    }
}

/// Resolves monster `id`'s localized name pointer purely read-only: first from
/// the loaded kernel monster text tables (`MONSTER_TEXTS[0..3]`, the same tables
/// `Mon_GetName` reads), falling back to the cached slot in `*0x0112a034`.
fn resolve_monster_name_ptr<M: Mem>(mem: &M, id: u32) -> u32 {
    let tbl_sym = if id.cast_signed() < 0x65 {
        MONSTER_TEXTS[0]
    } else if id.wrapping_sub(0x65) <= 0x4f {
        MONSTER_TEXTS[1]
    } else {
        MONSTER_TEXTS[2]
    };
    let table: u32 = mem.read(mem.rebase(tbl_sym));
    if table != 0 {
        let (record, strings) = excel_data(mem, id.cast_signed(), table);
        if record != 0 && strings != 0 {
            let off = u32::from(mem.read::<u16>(record));
            return strings.wrapping_add(off);
        }
    }
    let block: u32 = mem.read(mem.rebase(SA_MENU_SPS2_BLOCK));
    if block != 0 {
        return block.wrapping_add(0x198).wrapping_add(id.wrapping_mul(0x1d8));
    }
    0
}

fn read_slot_i32<M: Mem>(mem: &M, slots_base: u32, idx: i16) -> i32 {
    if idx < 0 || slots_base == 0 {
        return 0;
    }
    mem.read::<i32>(slots_base.wrapping_add((i32::from(idx) as u32).wrapping_mul(4)))
}

fn read_c_bytes<M: Mem>(mem: &M, at: u32, max_len: usize) -> Vec<u8> {
    if at == 0 {
        return Vec::new();
    }
    let mut out = Vec::new();
    for i in 0..max_len {
        let b: u8 = mem.read(at.wrapping_add(i as u32));
        if b == 0 {
            break;
        }
        out.push(b);
    }
    out
}

/// Reads the live `sa_menu` / Monster Arena state from `source` without writing to it.
#[must_use]
pub fn read_state<S: Source>(source: &S, update: u32) -> ArenaState {
    let mem = Overlay::new(source);
    let mask: u32 = mem.read(mem.rebase(MENU_MAIN_MASK));
    if mask & HELP_MASK == 0 {
        return ArenaState::default();
    }
    let slot_rec: u32 = mem.read(mem.rebase(MENU_SLOTS).wrapping_add(4 * SLOT_HELP));
    let ctrl_state: u32 = if slot_rec != 0 {
        mem.read(slot_rec.wrapping_add(0x1c))
    } else {
        0
    };
    let mode: u32 = mem.read(mem.rebase(HELP_MODE));
    let sbin: u32 = mem.read(mem.rebase(SA_MENU_SBIN));
    let lists: u32 = mem.read(mem.rebase(ML_LISTS));
    let page_count: u32 = mem.read::<i32>(mem.rebase(ML_COUNT)).max(0) as u32;
    let page: u32 = mem.read(mem.rebase(ML_CURRENT));
    let base: u32 = mem.read(mem.rebase(ML_BASE));
    let texts: u32 = mem.read(mem.rebase(ML_TEXTS));
    let text_base: u32 = mem.read(mem.rebase(ML_TEXT_BASE));
    let slots_base: u32 = mem.read(mem.rebase(ML_SLOTS));
    let target: u32 = mem.read(mem.rebase(ML_TARGET));
    let busy: u8 = mem.read(mem.rebase(ML_BUSY));
    let gil = ms_get_gil(&mem);
    let event_base = ms_get_save_event_flag(&mem);
    let event_bits = if event_base != 0 {
        mem.read::<u8>(event_base)
    } else {
        0
    };
    let unlock_quest: u8 = mem.read(mem.rebase(UNLOCK_QUEST_ADDR));

    let mut flags = FLAG_OPEN;
    if busy != 0 {
        flags |= FLAG_BUSY;
    }
    if event_bits & 0x01 != 0 {
        flags |= FLAG_ARENA_UNLOCKED;
    }
    if sbin == SBIN_MONSTER_ARENA {
        flags |= FLAG_IS_MONSTER_ARENA;
    }

    let mut out = ArenaState {
        update,
        flags,
        sbin,
        gil,
        page,
        page_count,
        target_rec: -1,
        ctrl_state,
        mode,
        unlock_quest,
        event_bits,
        items: Vec::new(),
    };

    if lists == 0 || base == 0 || texts == 0 || text_base == 0 || page >= page_count || target == 0 {
        return out;
    }
    // On Monster Arena (`sbin == 8`), page 0 is a 1-frame branch page that
    // immediately jumps to page 18 (pre-unlock) or page 20 (unlocked).
    // On Sphere Monitor (`sbin == 11`), pages 0, 15 (Fiend Jump) and 16 (Point
    // Jump) are 1-frame branch pages.
    if (sbin == SBIN_MONSTER_ARENA && page == 0)
        || (sbin == SBIN_SPHERE_MONITOR && matches!(page, 0 | 15 | 16))
    {
        return out;
    }

    let list_entry = lists.wrapping_add(page.wrapping_mul(8));
    let first_off: u32 = mem.read(list_entry);
    let first_rec = first_off.wrapping_add(base);
    let rec_count = (mem.read::<i16>(list_entry.wrapping_add(4)).max(0) as usize)
        .min(MAX_RECORDS_PER_PAGE);
    if rec_count == 0 {
        return out;
    }

    let page_end = first_rec.wrapping_add((rec_count as u32).wrapping_mul(RECORD_BYTES));
    let rec_index_of = |addr: u32| -> Option<i16> {
        if addr < first_rec || addr >= page_end {
            return None;
        }
        let delta = addr.wrapping_sub(first_rec);
        if !delta.is_multiple_of(RECORD_BYTES) {
            return None;
        }
        i16::try_from(delta / RECORD_BYTES).ok()
    };

    if let Some(ti) = rec_index_of(target) {
        out.target_rec = ti;
    }

    let mut ov = Overlay::new(source);
    // Point MES_BUFFER at our private overlay scratch so expand_codes's bounds
    // check (`out - MES_BUFFER < 0x4000`) always passes without touching guest.
    ov.write(ov.rebase(ML_OUT), SCRATCH_OUT);

    let getters_table: u32 = mem.read(mem.rebase(sa_msg::SCRIPT_GETTERS));

    // Evaluate navigation links on `ML_TARGET` even when `target` is an off-screen
    // `Dummy` record (used by s_monitor / now_help article pages for Cancel -> Back).
    if let Some(ti) = rec_index_of(target) {
        let trec = first_rec.wrapping_add((ti as u32).wrapping_mul(RECORD_BYTES));
        ov.write(ov.rebase(ML_IS_TARGET), 1u32);
        let mut tnav = [NAV_NONE; 8];
        for (d, slot_nav) in tnav.iter_mut().enumerate() {
            let link = (d as u32) * 0xc;
            let rel: u32 = mem.read(trec.wrapping_add(0x38 + link));
            if rel != 0 {
                let cond_idx = i32::from(mem.read::<i16>(trec.wrapping_add(0x30 + link)));
                let passed = if cond_idx < 0 || getters_table == 0 {
                    true
                } else {
                    let arg = i32::from(mem.read::<i16>(trec.wrapping_add(0x32 + link))).cast_unsigned();
                    let f: u32 = mem.read(getters_table.wrapping_add((cond_idx as u32).wrapping_mul(4)));
                    let mut link_trace = EvalTrace::new();
                    let r = eval_getter(&mut ov, f, arg, &mut link_trace);
                    let invert = mem.read::<u8>(trec.wrapping_add(0x34 + link)) != 0;
                    (r != 0) != invert
                };
                if passed {
                    let dest = rel.wrapping_add(base);
                    *slot_nav = rec_index_of(dest).unwrap_or(NAV_OTHER_PAGE);
                }
            }
        }
        let t_pick: i8 = mem.read(trec.wrapping_add(0xfb));
        if tnav[7] != NAV_NONE {
            out.flags |= FLAG_TARGET_CAN_BACK;
        } else if t_pick == 1 {
            out.flags |= FLAG_TARGET_CAN_EXIT;
        }
        if tnav[2] == NAV_OTHER_PAGE {
            out.flags |= FLAG_TARGET_HAS_PREV;
        }
        if tnav[3] == NAV_OTHER_PAGE {
            out.flags |= FLAG_TARGET_HAS_NEXT;
        }
    }

    // Track the last visible full-screen background sprite (`kind == 1`, >=500x400)
    // so non-focusable pre-background utility stubs (like s_monitor page 18 r01
    // "Directional Button SE" at y=13) painted over on PS2 are not emitted as text.
    let mut bg_rec: Option<usize> = None;
    for ri in 0..rec_count {
        let rec = first_rec.wrapping_add((ri as u32).wrapping_mul(RECORD_BYTES));
        if mem.read::<u8>(rec) != 1 {
            continue;
        }
        let bx: i16 = mem.read(rec.wrapping_add(4));
        let by: i16 = mem.read(rec.wrapping_add(6));
        let bw: i16 = mem.read(rec.wrapping_add(8));
        let bh: i16 = mem.read(rec.wrapping_add(0xa));
        let ox: i16 = mem.read(rec.wrapping_add(0xc));
        let oy: i16 = mem.read(rec.wrapping_add(0xe));
        let dx = read_slot_i32(&mem, slots_base, mem.read::<i16>(rec.wrapping_add(0x26)));
        let dy = read_slot_i32(&mem, slots_base, mem.read::<i16>(rec.wrapping_add(0x28)));
        let sx = i32::from(bx).wrapping_add(i32::from(ox)).wrapping_add(dx);
        let sy = i32::from(by).wrapping_add(i32::from(oy)).wrapping_add(dy);
        if sx <= 4 && sy <= 4 && bw >= 500 && bh >= 400 {
            ov.write(ov.rebase(ML_IS_TARGET), 0u32);
            let mut bg_trace = EvalTrace::new();
            if to::menu_record_condition(&mut ov, rec, |m, f, a| {
                eval_getter(m, f, a, &mut bg_trace)
            }) == 0
            {
                bg_rec = Some(ri);
            }
        }
    }

    let mut dialog_open = false;

    for ri in 0..rec_count {
        let rec = first_rec.wrapping_add((ri as u32).wrapping_mul(RECORD_BYTES));
        let kind: u8 = mem.read(rec);
        if kind != 0 && kind != 3 && kind != 6 {
            continue;
        }

        let mut base_x: i16 = mem.read(rec.wrapping_add(4));
        let mut base_y: i16 = mem.read(rec.wrapping_add(6));
        let off_x: i16 = mem.read(rec.wrapping_add(0xc));
        let off_y: i16 = mem.read(rec.wrapping_add(0xe));
        let dx_slot: i16 = mem.read(rec.wrapping_add(0x26));
        let dy_slot: i16 = mem.read(rec.wrapping_add(0x28));
        let dx = read_slot_i32(&mem, slots_base, dx_slot);
        let dy = read_slot_i32(&mem, slots_base, dy_slot);
        let x = i32::from(base_x)
            .wrapping_add(i32::from(off_x))
            .wrapping_add(dx);
        let y = i32::from(base_y)
            .wrapping_add(i32::from(off_y))
            .wrapping_add(dy);

        // Filter out off-screen utility triggers (y < 0) and inactive shifted
        // dialogs (x >= 512).
        if !(0..512).contains(&x) || !(0..416).contains(&y) {
            continue;
        }

        let is_target = rec == target;
        // Set ML_IS_TARGET before evaluating record or link conditions, matching menu_list_draw.
        ov.write(ov.rebase(ML_IS_TARGET), u32::from(is_target));

        // Check record condition (0 means visible).
        let mut cond_trace = EvalTrace::new();
        let cond_fail = to::menu_record_condition(&mut ov, rec, |m, f, a| {
            eval_getter(m, f, a, &mut cond_trace)
        });
        if cond_fail != 0 {
            continue;
        }

        // In mon_boku, every modal confirm/notice record sits at base_x >= 512 and slides left (-400).
        let from_dialog = kind != 6 && base_x >= 512;

        // Decode 8-direction navigation links (U, D, L, R, Confirm/0x20, Sq, Tr, Cancel/0x40),
        // gating each link on its condition (+0x30 getter, +0x32 arg, +0x34 invert) like cursor_step.
        let mut nav = [NAV_NONE; 8];
        let mut any_link = false;
        if kind != 6 {
            for (d, slot_nav) in nav.iter_mut().enumerate() {
                let link = (d as u32) * 0xc;
                let rel: u32 = mem.read(rec.wrapping_add(0x38 + link));
                if rel != 0 {
                    let cond_idx = i32::from(mem.read::<i16>(rec.wrapping_add(0x30 + link)));
                    let passed = if cond_idx < 0 || getters_table == 0 {
                        true
                    } else {
                        let arg = i32::from(mem.read::<i16>(rec.wrapping_add(0x32 + link))).cast_unsigned();
                        let f: u32 = mem.read(getters_table.wrapping_add((cond_idx as u32).wrapping_mul(4)));
                        let mut link_trace = EvalTrace::new();
                        let r = eval_getter(&mut ov, f, arg, &mut link_trace);
                        let invert = mem.read::<u8>(rec.wrapping_add(0x34 + link)) != 0;
                        (r != 0) != invert
                    };
                    if passed {
                        any_link = true;
                        let dest = rel.wrapping_add(base);
                        *slot_nav = rec_index_of(dest).unwrap_or(NAV_OTHER_PAGE);
                    }
                }
            }
        }
        let pick_btn: i8 = mem.read(rec.wrapping_add(0xfb));
        let focusable = kind != 6 && (is_target || any_link || pick_btn != 0);

        // Drop non-focusable kind-0 records drawn before a full-screen background sprite.
        if kind == 0 && !focusable && bg_rec.is_some_and(|bg| ri < bg) {
            continue;
        }

        let mut trace = EvalTrace::new();
        let mut text = Vec::new();
        let mut digit_mode = 0u8;
        let mut digit_value = 0i32;
        let mut digit_gold = false;
        let mut has_frame = false;

        if kind == 6 {
            // Help / Sphere Monitor diagram picture (`help.rs` draw_picture):
            // `picture = i16(+0x16) + slot(+0x18)`; special helpgra textures (`+0x14 == 0x30`)
            // subtract 0xe (`14`) before formatting `help%d.dds.phyre` and sizing via `menu_picture_size`.
            let raw_num = i32::from(mem.read::<i16>(rec.wrapping_add(0x16)))
                .wrapping_add(read_slot_i32(&mem, slots_base, mem.read::<i16>(rec.wrapping_add(0x18))));
            let table_id: u16 = mem.read(rec.wrapping_add(0x14));
            let pic_id = if table_id == 0x30 {
                raw_num.wrapping_sub(0xe)
            } else {
                raw_num
            };
            if pic_id <= 0 {
                continue;
            }
            let rec_w: u16 = mem.read(rec.wrapping_add(8));
            let rec_h: u16 = mem.read(rec.wrapping_add(0xa));
            ov.write(SCRATCH_PIC_W, rec_w);
            ov.write(SCRATCH_PIC_H, rec_h);
            to::menu_picture_size(&mut ov, page, pic_id as u32, SCRATCH_PIC_W, SCRATCH_PIC_H);
            let pw: u16 = ov.read(SCRATCH_PIC_W);
            let ph: u16 = ov.read(SCRATCH_PIC_H);
            base_x = i16::try_from(pw).unwrap_or(i16::MAX);
            base_y = i16::try_from(ph).unwrap_or(i16::MAX);
            digit_value = pic_id;
            trace.capture_index = i16::try_from(pic_id).unwrap_or(-1);
        } else if kind == 0 {
            let text_idx_base = i32::from(mem.read::<i16>(rec.wrapping_add(0x16)));
            let slot18 = read_slot_i32(&mem, slots_base, mem.read::<i16>(rec.wrapping_add(0x18)));
            let slot24 = read_slot_i32(&mem, slots_base, mem.read::<i16>(rec.wrapping_add(0x24)));
            let text_idx = text_idx_base.wrapping_add(slot18);
            if text_idx >= 0 {
                let text_off: u32 = mem.read(texts.wrapping_add((text_idx as u32).wrapping_mul(4)));
                let text_ptr = text_off.wrapping_add(text_base);
                ov.write(ov.rebase(ML_IS_TARGET), u32::from(is_target));
                ov.write(ov.rebase(DIGIT_MODE), 0u32);
                ov.write(ov.rebase(DIGIT_VALUE), 0u32);
                ov.write(ov.rebase(DIGIT_COLOUR), 0u32);
                ov.write(SCRATCH_OUT, 0u8);
                ov.write(SCRATCH_FLAG, 0u32);
                sa_msg::expand_codes(
                    &mut ov,
                    [SCRATCH_OUT, text_ptr, slot24 as u32, 0, SCRATCH_FLAG],
                    SCRATCH_EXPAND,
                    |m, addr, args| {
                        let sym = addr
                            .wrapping_sub(m.image_base())
                            .wrapping_add(ffx_bridge::IMAGE_BASE);
                        match sym {
                            sa_msg::MENU_TEXT_CODE if args.len() >= 3 => {
                                to::menu_text_code(m, args[0], args[1], args[2], |m2, f, a| {
                                    eval_getter(m2, f, a, &mut trace)
                                });
                                0
                            }
                            sa_msg::YI_ASSERT | sa_msg::RANGE_CHECK_FAILURE => {
                                panic!("sa_menu expand_codes hit bounds assert");
                            }
                            _ => eval_getter(m, addr, args.first().copied().unwrap_or(0), &mut trace),
                        }
                    },
                );
                text = read_c_bytes(&ov, SCRATCH_OUT, MAX_TEXT_BYTES);
                digit_mode = u8::try_from(ov.read::<u32>(ov.rebase(DIGIT_MODE))).unwrap_or(0);
                digit_value = ov.read::<i32>(ov.rebase(DIGIT_VALUE));
                digit_gold = ov.read::<u32>(ov.rebase(DIGIT_COLOUR)) != 0;
                has_frame = ov.read::<u32>(SCRATCH_FLAG) != 0;
            }
        } else if kind == 3 {
            let getter_idx = i32::from(mem.read::<i16>(rec.wrapping_add(0x16)));
            if getter_idx >= 0 {
                let getters_table: u32 = mem.read(mem.rebase(sa_msg::SCRIPT_GETTERS));
                if getters_table != 0 {
                    let f: u32 =
                        mem.read(getters_table.wrapping_add((getter_idx as u32).wrapping_mul(4)));
                    let arg =
                        read_slot_i32(&mem, slots_base, mem.read::<i16>(rec.wrapping_add(0x18)))
                            as u32;
                    digit_value = eval_getter(&mut ov, f, arg, &mut trace).cast_signed();
                    digit_mode = 1;
                }
            }
        }

        // Skip records that produced neither text nor digits nor pictures and are not focusable.
        if kind != 6 && text.is_empty() && digit_mode == 0 && !focusable {
            continue;
        }
        // Skip whitespace-only non-focusable script stubs (e.g. SFX/trigger hooks).
        if kind != 6 && !focusable && digit_mode == 0 && text.iter().all(|&b| b == 0x3a || b == 0x02 || b == 0x03) {
            continue;
        }

        if from_dialog {
            dialog_open = true;
        }

        let mut rec_flags = 0u8;
        if is_target {
            rec_flags |= REC_IS_TARGET;
        }
        if focusable {
            rec_flags |= REC_FOCUSABLE;
        }
        if has_frame {
            rec_flags |= REC_HAS_FRAME;
        }
        if digit_mode != 0 {
            rec_flags |= REC_HAS_DIGIT;
        }
        if digit_gold {
            rec_flags |= REC_DIGIT_GOLD;
        }
        if from_dialog {
            rec_flags |= REC_FROM_DIALOG;
        }
        if text.len() >= 2 && text[0] == 0x0a && text[1] == 0x52 {
            rec_flags |= REC_DIMMED;
        }
        if pick_btn == 1 {
            rec_flags |= REC_CAN_EXIT;
        }

        out.items.push(ArenaItem {
            rec_index: ri as u16,
            kind,
            flags: rec_flags,
            x: x.clamp(i32::from(i16::MIN), i32::from(i16::MAX)) as i16,
            y: y.clamp(i32::from(i16::MIN), i32::from(i16::MAX)) as i16,
            base_x,
            base_y,
            digit_mode,
            capture_index: trace.capture_index,
            digit_value,
            monster_id: trace.monster_id,
            nav,
            text,
        });
    }

    out.flags |= FLAG_READY;
    if dialog_open {
        out.flags |= FLAG_DIALOG_OPEN;
    }
    out
}

/// Encodes [`ArenaState`] into the `"FXAR"` v1 wire format.
#[must_use]
pub fn encode(state: &ArenaState) -> Vec<u8> {
    let text_total: usize = state.items.iter().map(|it| it.text.len()).sum();
    let mut out = Vec::with_capacity(HEADER_BYTES + state.items.len() * ITEM_PREFIX_BYTES + text_total);
    out.extend_from_slice(&MAGIC);
    out.extend_from_slice(&VERSION.to_le_bytes());
    out.extend_from_slice(&state.flags.to_le_bytes());
    out.extend_from_slice(&state.update.to_le_bytes());
    out.extend_from_slice(&state.sbin.to_le_bytes());
    out.extend_from_slice(&state.gil.to_le_bytes());
    out.extend_from_slice(&state.page.to_le_bytes());
    out.extend_from_slice(&state.page_count.to_le_bytes());
    out.extend_from_slice(&state.target_rec.to_le_bytes());
    let item_count = u16::try_from(state.items.len()).unwrap_or(u16::MAX);
    out.extend_from_slice(&item_count.to_le_bytes());
    out.extend_from_slice(&state.ctrl_state.to_le_bytes());
    out.extend_from_slice(&state.mode.to_le_bytes());
    out.push(state.unlock_quest);
    out.push(state.event_bits);
    out.extend_from_slice(&[0u8; 6]);
    debug_assert_eq!(out.len(), HEADER_BYTES);

    for it in state.items.iter().take(usize::from(item_count)) {
        out.extend_from_slice(&it.rec_index.to_le_bytes());
        out.push(it.kind);
        out.push(it.flags);
        out.extend_from_slice(&it.x.to_le_bytes());
        out.extend_from_slice(&it.y.to_le_bytes());
        out.extend_from_slice(&it.base_x.to_le_bytes());
        out.extend_from_slice(&it.base_y.to_le_bytes());
        out.push(it.digit_mode);
        out.push(0u8);
        out.extend_from_slice(&it.capture_index.to_le_bytes());
        out.extend_from_slice(&it.digit_value.to_le_bytes());
        out.extend_from_slice(&it.monster_id.to_le_bytes());
        for &n in &it.nav {
            out.extend_from_slice(&n.to_le_bytes());
        }
        let tlen = u16::try_from(it.text.len().min(MAX_TEXT_BYTES)).unwrap_or(0);
        out.extend_from_slice(&tlen.to_le_bytes());
        out.extend_from_slice(&it.text[..usize::from(tlen)]);
    }
    out
}

#[derive(Default)]
struct Cached {
    state: ArenaState,
    encoded: Vec<u8>,
}

static OPEN: AtomicBool = AtomicBool::new(false);

fn newest() -> &'static Mutex<Cached> {
    static S: OnceLock<Mutex<Cached>> = OnceLock::new();
    S.get_or_init(|| Mutex::new(Cached::default()))
}

pub fn reset() {
    OPEN.store(false, Ordering::Release);
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = Cached::default();
}

#[must_use]
pub fn is_open() -> bool {
    OPEN.load(Ordering::Acquire)
}

#[allow(dead_code)]
#[must_use]
pub fn state() -> ArenaState {
    newest()
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
        .state
        .clone()
}

/// Copies the pre-encoded `"FXAR"` v1 bytes into `out` (reusing its capacity)
/// and returns `true` while slot `0xb` is open.
pub fn copy_encoded(out: &mut Vec<u8>) -> bool {
    let guard = newest().lock().unwrap_or_else(PoisonError::into_inner);
    if (guard.state.flags & FLAG_OPEN) == 0 || guard.encoded.is_empty() {
        out.clear();
        return false;
    }
    out.clear();
    out.extend_from_slice(&guard.encoded);
    true
}

/// Registers the update-boundary observer on `shared`.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else {
            return;
        };
        let mask = if arena.is_mapped(MENU_MAIN_MASK, 4) {
            let mut buf = [0u8; 4];
            arena.read_bytes(MENU_MAIN_MASK, &mut buf);
            u32::from_le_bytes(buf)
        } else {
            0
        };
        if (mask & HELP_MASK) == 0 {
            if OPEN.load(Ordering::Acquire) && OPEN.swap(false, Ordering::AcqRel) {
                let mut guard = newest().lock().unwrap_or_else(PoisonError::into_inner);
                guard.state = ArenaState {
                    update: snap.update,
                    ..ArenaState::default()
                };
                guard.encoded.clear();
            }
            return;
        }
        let snapshot = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            read_state(&arena, snap.update)
        }))
        .unwrap_or_else(|_| ArenaState {
            update: snap.update,
            ..ArenaState::default()
        });
        let open = (snapshot.flags & FLAG_OPEN) != 0;
        let encoded = if open { encode(&snapshot) } else { Vec::new() };
        OPEN.store(open, Ordering::Release);
        let mut guard = newest().lock().unwrap_or_else(PoisonError::into_inner);
        guard.state = snapshot;
        guard.encoded = encoded;
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::BTreeMap;

    struct FakeMem {
        bytes: BTreeMap<u32, u8>,
    }

    impl FakeMem {
        fn new() -> Self {
            Self {
                bytes: BTreeMap::new(),
            }
        }
        fn w8(&mut self, a: u32, v: u8) {
            self.bytes.insert(a, v);
        }
        fn w16(&mut self, a: u32, v: u16) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.w8(a + i as u32, b);
            }
        }
        fn w32(&mut self, a: u32, v: u32) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.w8(a + i as u32, b);
            }
        }
        fn wbytes(&mut self, a: u32, bs: &[u8]) {
            for (i, &b) in bs.iter().enumerate() {
                self.w8(a + i as u32, b);
            }
        }
    }

    impl Source for FakeMem {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let mut all = true;
            for (i, b) in out.iter_mut().enumerate() {
                if let Some(&v) = self.bytes.get(&addr.wrapping_add(i as u32)) {
                    *b = v;
                } else {
                    *b = 0;
                    all = false;
                }
            }
            all
        }
    }

    #[test]
    fn closed_when_help_mask_clear() {
        let mem = FakeMem::new();
        let st = read_state(&mem, 10);
        assert_eq!(st.flags & FLAG_OPEN, 0);
        assert!(st.items.is_empty());
    }

    #[test]
    fn reads_mon_boku_fiend_row_digits_and_dialog_and_encodes_fxar() {
        let mut mem = FakeMem::new();
        const BASE: u32 = 0x0500_0000;
        const LISTS: u32 = 0x0501_0000;
        const TEXTS: u32 = 0x0502_0000;
        const TEXT_BASE: u32 = 0x0503_0000;
        const SLOTS: u32 = 0x0504_0000;
        const GETTERS: u32 = 0x00c4_0f30;
        const SPS2_BLK: u32 = 0x0505_0000;

        mem.w32(MENU_MAIN_MASK, HELP_MASK);
        mem.w32(SA_MENU_SBIN, SBIN_MONSTER_ARENA);
        mem.w32(ML_LISTS, LISTS);
        mem.w32(ML_COUNT, 31);
        mem.w32(ML_CURRENT, 2);
        mem.w32(ML_BASE, BASE);
        mem.w32(ML_TEXTS, TEXTS);
        mem.w32(ML_TEXT_BASE, TEXT_BASE);
        mem.w32(ML_SLOTS, SLOTS);
        mem.w32(sa_msg::SCRIPT_GETTERS, GETTERS);
        mem.w32(SA_MENU_SPS2_BLOCK, SPS2_BLK);

        // Install getters [12] capture count and [251] fee
        mem.w32(GETTERS + 12 * 4, 0x0077_2790);
        mem.w32(GETTERS + 251 * 4, 0x0077_2dc0);

        // Save gil, capture count[8] = 4, monster[9] fee = 1500
        mem.w32(ffx_battle::save::bridge::GIL.sym, 123_456);
        mem.w8(ffx_battle::save::bridge::CAPTURES.sym + 8, 4);
        mem.w32(SPS2_BLK + 9 * 0x1d8 + 0x194, 1500);
        let ev = ms_get_save_event_flag(&Overlay::new(&mem));
        mem.w8(ev, 0x01);

        // Page 2 has 4 records at offset 0x100:
        // [0] off-screen y=-47 (must be skipped)
        // [1] fiend name at (118, 93), target! text = "Dingo" (FFX bytes)
        // [2] capture count at (185, 94), 0x0b 0xf4 getter 12 arg 8 flag 1
        // [3] shifted dialog at base (574, 197), dxSlot=2, ML_SLOTS[2] = -400 -> x=174!
        let rec_off = 0x100u32;
        mem.w32(LISTS + 2 * 8, rec_off);
        mem.w16(LISTS + 2 * 8 + 4, 4);

        let rec_addr = |i: u32| BASE + rec_off + i * RECORD_BYTES;
        mem.w32(ML_TARGET, rec_addr(1));

        // Common init: cond=-1, slot18=-1, slot24=-1, dxSlot=-1, dySlot=-1, link conds=-1
        for i in 0..4u32 {
            let r = rec_addr(i);
            mem.w8(r, 0);
            mem.w16(r + 0x18, 0xffff);
            mem.w16(r + 0x20, 0xffff);
            mem.w16(r + 0x24, 0xffff);
            mem.w16(r + 0x26, 0xffff);
            mem.w16(r + 0x28, 0xffff);
            for d in 0..8u32 {
                mem.w16(r + 0x30 + d * 0xc, 0xffff);
            }
        }

        // [0] offscreen
        mem.w16(rec_addr(0) + 4, 45);
        mem.w16(rec_addr(0) + 6, (-47i16) as u16);
        mem.w16(rec_addr(0) + 0x16, 0);
        mem.w32(TEXTS, 0x10);
        mem.wbytes(TEXT_BASE + 0x10, &[0x50, 0x00]);

        // [1] Dingo name, target, link Down -> rec 1 (self), link Left -> blocked by failing cond, Cancel -> other page
        mem.w16(rec_addr(1) + 4, 118);
        mem.w16(rec_addr(1) + 6, 93);
        mem.w16(rec_addr(1) + 0x16, 1);
        mem.w32(rec_addr(1) + 0x38 + 0xc, rec_off + RECORD_BYTES); // D -> rec 1
        // L (dir 2) has a non-zero target but condition getter 12 (capture[27] == 0) fails -> must be NAV_NONE
        mem.w16(rec_addr(1) + 0x30 + 2 * 0xc, 12);
        mem.w16(rec_addr(1) + 0x32 + 2 * 0xc, 27);
        mem.w8(rec_addr(1) + 0x34 + 2 * 0xc, 0);
        mem.w32(rec_addr(1) + 0x38 + 2 * 0xc, 0x9000);
        mem.w32(rec_addr(1) + 0x38 + 7 * 0xc, 0x9000); // Cancel -> other page
        mem.w32(TEXTS + 4, 0x20);
        mem.wbytes(TEXT_BASE + 0x20, &[0x53, 0x78, 0x7d, 0x76, 0x7e, 0x00]); // "Dingo"

        // [2] capture count digit via 0x0b 0xf4: w0 = (12 << 16) | (0 << 8) | 0, w1 = (1 << 16) | 8
        mem.w16(rec_addr(2) + 4, 185);
        mem.w16(rec_addr(2) + 6, 94);
        mem.w16(rec_addr(2) + 0x16, 2);
        mem.w32(TEXTS + 8, 0x40);
        let mut code = vec![0x0bu8, 0xf4];
        code.extend_from_slice(&(12u32 << 16).to_le_bytes());
        code.extend_from_slice(&((1u32 << 16) | 8u32).to_le_bytes());
        code.push(0);
        mem.wbytes(TEXT_BASE + 0x40, &code);

        // [3] shifted dialog with fee digit (gold)
        mem.w16(rec_addr(3) + 4, 574);
        mem.w16(rec_addr(3) + 6, 197);
        mem.w16(rec_addr(3) + 0x16, 3);
        mem.w16(rec_addr(3) + 0x26, 2); // dxSlot = 2
        mem.w32(SLOTS + 2 * 4, (-400i32) as u32);
        mem.w32(TEXTS + 12, 0x60);
        let mut code3 = vec![0x0bu8, 0xf9, 0x0b, 0xf4];
        code3.extend_from_slice(&(251u32 << 16).to_le_bytes());
        code3.extend_from_slice(&((2u32 << 16) | 9u32).to_le_bytes());
        code3.push(0);
        mem.wbytes(TEXT_BASE + 0x60, &code3);

        let st = read_state(&mem, 99);
        assert_eq!(
            st.flags,
            FLAG_OPEN
                | FLAG_READY
                | FLAG_DIALOG_OPEN
                | FLAG_ARENA_UNLOCKED
                | FLAG_IS_MONSTER_ARENA
                | FLAG_TARGET_CAN_BACK
        );
        assert_eq!(st.gil, 123_456);
        assert_eq!(st.page, 2);
        assert_eq!(st.target_rec, 1);
        assert_eq!(st.items.len(), 3);

        // Item 0: Dingo
        assert_eq!(st.items[0].rec_index, 1);
        assert_ne!(st.items[0].flags & REC_IS_TARGET, 0);
        assert_ne!(st.items[0].flags & REC_FOCUSABLE, 0);
        assert_eq!(st.items[0].nav[1], 1);
        assert_eq!(st.items[0].nav[2], NAV_NONE);
        assert_eq!(st.items[0].nav[7], NAV_OTHER_PAGE);
        assert_eq!(st.items[0].text, vec![0x53, 0x78, 0x7d, 0x76, 0x7e]);

        // Item 1: capture count 4
        assert_eq!(st.items[1].rec_index, 2);
        assert_eq!(st.items[1].digit_mode, 1);
        assert_eq!(st.items[1].digit_value, 4);
        assert_eq!(st.items[1].capture_index, 8);

        // Item 2: shifted dialog at x=174, gold fee 1500
        assert_eq!(st.items[2].rec_index, 3);
        assert_eq!(st.items[2].x, 174);
        assert_eq!(st.items[2].base_x, 574);
        assert_ne!(st.items[2].flags & REC_FROM_DIALOG, 0);
        assert_ne!(st.items[2].flags & REC_DIGIT_GOLD, 0);
        assert_eq!(st.items[2].digit_mode, 2);
        assert_eq!(st.items[2].digit_value, 1500);
        assert_eq!(st.items[2].monster_id, 9);

        let wire = encode(&st);
        assert_eq!(&wire[0..4], b"FXAR");
        assert_eq!(u16::from_le_bytes([wire[4], wire[5]]), VERSION);
        assert_eq!(u16::from_le_bytes([wire[30], wire[31]]), 3);
    }

    #[test]
    fn reads_sphere_monitor_pictures_occluded_sfx_and_offscreen_dummy_back() {
        let mut mem = FakeMem::new();
        const BASE: u32 = 0x0500_0000;
        const LISTS: u32 = 0x0501_0000;
        const TEXTS: u32 = 0x0502_0000;
        const TEXT_BASE: u32 = 0x0503_0000;
        const SLOTS: u32 = 0x0504_0000;
        const GETTERS: u32 = 0x00c4_0f30;

        mem.w32(MENU_MAIN_MASK, HELP_MASK);
        mem.w32(SA_MENU_SBIN, SBIN_SPHERE_MONITOR);
        mem.w32(ML_LISTS, LISTS);
        mem.w32(ML_COUNT, 34);
        mem.w32(ML_BASE, BASE);
        mem.w32(ML_TEXTS, TEXTS);
        mem.w32(ML_TEXT_BASE, TEXT_BASE);
        mem.w32(ML_SLOTS, SLOTS);
        mem.w32(sa_msg::SCRIPT_GETTERS, GETTERS);
        mem.w32(GETTERS + 11 * 4, 0x0077_2730);
        mem.w16(SAVE_SPHERE_MONITOR, 7);

        // Verify getter 11 (`AtelGetSphereMonitor`) returns 7 on a private overlay.
        let mut ov = Overlay::new(&mem);
        let mut tr = EvalTrace::new();
        assert_eq!(eval_getter(&mut ov, 0x0077_2730, 0, &mut tr), 7);

        // Jump pages (0, 15, 16) must not report FLAG_READY.
        let rec_off = 0x100u32;
        for jump_page in [0u32, 15, 16] {
            mem.w32(ML_CURRENT, jump_page);
            mem.w32(LISTS + jump_page * 8, rec_off);
            mem.w16(LISTS + jump_page * 8 + 4, 1);
            mem.w32(ML_TARGET, BASE + rec_off);
            let js = read_state(&mem, 1);
            assert_eq!(js.flags & FLAG_READY, 0, "jump page {jump_page} must not be ready");
        }

        // Page 19 (Basic Controls Normal Mode):
        // [0] stray SFX stub at (75, 13) BEFORE full-screen bg -> must be occluded!
        // [1] full-screen background sprite (kind=1, 0,0, 511x415)
        // [2] off-screen Dummy target at (-31, -46) with Cancel -> other page
        // [3] Title at (60, 40)
        // [4] Picture kind=6 at (8, 72), table=0x30, idx=19 -> pic_id=5, sized 512x512 via menu_picture_size
        mem.w32(ML_CURRENT, 19);
        mem.w32(LISTS + 19 * 8, rec_off);
        mem.w16(LISTS + 19 * 8 + 4, 5);
        let rec_addr = |i: u32| BASE + rec_off + i * RECORD_BYTES;
        mem.w32(ML_TARGET, rec_addr(2));

        for i in 0..5u32 {
            let r = rec_addr(i);
            mem.w16(r + 0x18, 0xffff);
            mem.w16(r + 0x20, 0xffff);
            mem.w16(r + 0x24, 0xffff);
            mem.w16(r + 0x26, 0xffff);
            mem.w16(r + 0x28, 0xffff);
            for d in 0..8u32 {
                mem.w16(r + 0x30 + d * 0xc, 0xffff);
            }
        }

        // [0] occluded SFX stub
        mem.w8(rec_addr(0), 0);
        mem.w16(rec_addr(0) + 4, 75);
        mem.w16(rec_addr(0) + 6, 13);
        mem.w16(rec_addr(0) + 0x16, 0);
        mem.w32(TEXTS, 0x10);
        mem.wbytes(TEXT_BASE + 0x10, &[0x62, 0x54, 0x00]); // "SE"

        // [1] full-screen background sprite
        mem.w8(rec_addr(1), 1);
        mem.w16(rec_addr(1) + 4, 0);
        mem.w16(rec_addr(1) + 6, 0);
        mem.w16(rec_addr(1) + 8, 511);
        mem.w16(rec_addr(1) + 0xa, 415);

        // [2] off-screen Dummy target with Cancel link
        mem.w8(rec_addr(2), 0);
        mem.w16(rec_addr(2) + 4, (-31i16) as u16);
        mem.w16(rec_addr(2) + 6, (-46i16) as u16);
        mem.w16(rec_addr(2) + 0x16, 0);
        mem.w32(rec_addr(2) + 0x38 + 7 * 0xc, 0x9000); // Cancel -> other page

        // [3] visible Title (and verify >512-byte help articles are not truncated)
        mem.w8(rec_addr(3), 0);
        mem.w16(rec_addr(3) + 4, 60);
        mem.w16(rec_addr(3) + 6, 40);
        mem.w16(rec_addr(3) + 0x16, 1);
        mem.w32(TEXTS + 4, 0x20);
        let mut long_article = vec![0x70u8; 700];
        long_article.push(0x00);
        mem.wbytes(TEXT_BASE + 0x20, &long_article);

        // [4] kind=6 picture (table 0x30, raw idx 19 -> help5, 512x512)
        mem.w8(rec_addr(4), 6);
        mem.w16(rec_addr(4) + 4, 8);
        mem.w16(rec_addr(4) + 6, 72);
        mem.w16(rec_addr(4) + 0x14, 0x30);
        mem.w16(rec_addr(4) + 0x16, 19);

        let st = read_state(&mem, 42);
        assert_ne!(st.flags & FLAG_READY, 0);
        assert_ne!(st.flags & FLAG_TARGET_CAN_BACK, 0);
        assert_eq!(st.flags & FLAG_TARGET_CAN_EXIT, 0);
        assert_eq!(st.items.len(), 2, "occluded r0 must be dropped; title + picture kept");
        assert_eq!(st.items[0].rec_index, 3);
        assert_eq!(st.items[0].kind, 0);
        assert_eq!(st.items[0].text.len(), 700, "long help articles (>512 bytes) must not truncate");
        assert_eq!(st.items[1].rec_index, 4);
        assert_eq!(st.items[1].kind, 6);
        assert_eq!(st.items[1].digit_value, 5);
        assert_eq!(st.items[1].base_x, 512);
        assert_eq!(st.items[1].base_y, 512);

        // Also verify Triangle > Help (`SBIN_HELP`, page 5) resolves the same help5 picture.
        mem.w32(SA_MENU_SBIN, SBIN_HELP);
        mem.w32(ML_CURRENT, 5);
        mem.w32(LISTS + 5 * 8, rec_off);
        mem.w16(LISTS + 5 * 8 + 4, 5);
        let hst = read_state(&mem, 43);
        assert_eq!(hst.sbin, SBIN_HELP);
        assert_ne!(hst.flags & FLAG_READY, 0);
        assert_eq!(hst.items.len(), 2);
        assert_eq!(hst.items[1].kind, 6);
        assert_eq!(hst.items[1].digit_value, 5);
        assert_eq!(hst.items[1].base_x, 512);
        assert_eq!(hst.items[1].base_y, 512);
    }
}
