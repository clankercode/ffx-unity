// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B98, msg-skip): message lock diagnostics and fast message skip.

use std::sync::OnceLock;
use std::sync::atomic::{AtomicU32, Ordering};
use std::time::Instant;

use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

// Game addresses (ffx.sym / upstream ffx-rust).
const TO_CONTROL_MESSAGE_WINDOW: u32 = 0x008a_b910;
const TO_OPEN_WINDOW_AND_MESSAGE: u32 = 0x008a_de10;
const TO_GET_CONTROL_PAD_STATUS: u32 = 0x008b_6b70;
const TO_FUNC_PAD_MESSAGE_NORMAL: u32 = 0x008b_64a0;
const MSG_CLOSE_WINDOW: u32 = 0x0086_40f0;
const TK_MENU_MESSAGE_LAYOUT: u32 = 0x008d_e370;
const TK_MENU_MESSAGE_LAYOUT2: u32 = 0x008d_e5d0;
const ATEL_RUN_CTRL_WORKERS: u32 = 0x0086_7950;

// Game globals.
const ATEL_BANK: u32 = 0x0132_6b82;
const ATEL_MSG_WINDOWS: u32 = 0x0132_6d70;
const ATEL_MSG_STRIDE: u32 = 0x2c;
const TO_WINDOWS: u32 = 0x0187_6da8;
const TO_MSG_WINDOWS: u32 = 0x0186_76f0;
const SCRIPT_CONTEXT: u32 = 0x0132_6b28;
const SCALE_PAIR: u32 = 0x0132_5b98;
const ATEL_PAD_PRESSED: u32 = 0x0132_70d0;
const TO_PAD_HELD: u32 = 0x025d_09d2;
const TO_PAD_TRIG: u32 = 0x025d_09d4;
const VOICE_PLAYING_FLAG: u32 = 0x0132_5ae4;
const SOUND_WAIT_FLAG: u32 = 0x0132_5aec;
const SND_VOICE_FLAGS: u32 = 0x0132_ff10;
const CURRENT_MAP_NO: u32 = 0x012f_bc40;

static START: OnceLock<Instant> = OnceLock::new();
static TRACE_TAIL: AtomicU32 = AtomicU32::new(0);

fn wall_ms() -> u64 {
    let start = START.get_or_init(Instant::now);
    u64::try_from(start.elapsed().as_millis()).unwrap_or(u64::MAX)
}

fn trace_enabled() -> bool {
    std::env::var_os("FFXU_MSG_TRACE").is_some_and(|v| v == "1")
        || std::env::args().any(|a| a == "--msg-trace")
}

pub fn register(table: &mut Table) {
    if !trace_enabled() {
        return;
    }
    let _ = START.get_or_init(Instant::now);
    for (at, hook) in [
        (TO_CONTROL_MESSAGE_WINDOW, Link::Rust(on_control_message_window)),
        (TO_OPEN_WINDOW_AND_MESSAGE, Link::Rust(on_open_window_and_message)),
        (TO_GET_CONTROL_PAD_STATUS, Link::Rust(on_get_control_pad_status)),
        (TO_FUNC_PAD_MESSAGE_NORMAL, Link::Rust(on_func_pad_message_normal)),
        (MSG_CLOSE_WINDOW, Link::Rust(on_msg_close_window)),
        (TK_MENU_MESSAGE_LAYOUT, Link::Rust(on_layout)),
        (TK_MENU_MESSAGE_LAYOUT2, Link::Rust(on_layout2)),
        (ATEL_RUN_CTRL_WORKERS, Link::Rust(on_run_ctrl_workers)),
    ] {
        assert!(table.chain(at, hook), "missing msg_skip port {at:#x}");
    }
}

fn tick_and_update(e: &Exec) -> (u32, u32) {
    (crate::media::updates(), e.shared().clock.frame())
}

fn any_window_open(e: &Exec) -> bool {
    let mem = e.mem();
    let bank = mem.read::<i8>(ATEL_BANK).clamp(0, 1).cast_unsigned();
    for i in 0..8u32 {
        let aw = ATEL_MSG_WINDOWS + (u32::from(bank) * 8 + i) * ATEL_MSG_STRIDE;
        if mem.read::<u16>(aw + 0x14) != 0 {
            return true;
        }
        let mw: u32 = mem.read(TO_MSG_WINDOWS + i * 4);
        if mw != 0 && mem.read::<u16>(mw) != 0 {
            return true;
        }
    }
    false
}

fn on_open_window_and_message(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let win = args.arg(Conv::Cdecl, 0);
    let ret = next.call(e, args);
    if e.is_main() {
        let (tick, upd) = tick_and_update(e);
        let mem = e.mem();
        let map = mem.read::<u32>(CURRENT_MAP_NO);
        let bank = mem.read::<i8>(ATEL_BANK).clamp(0, 1).cast_unsigned();
        let aw = ATEL_MSG_WINDOWS + (u32::from(bank) * 8 + win.min(7)) * ATEL_MSG_STRIDE;
        let atel_flags = mem.read::<u16>(aw + 0x16);
        let atel_type = mem.read::<u32>(aw + 0x18);
        let atel_mode = mem.read::<u8>(aw + 0x1d);
        eprintln!(
            "ffxu msg-trace: OPEN tick={tick} upd={upd} ms={} map={map} w={win} bank={bank} atel_flags={atel_flags:#x} atel_type={atel_type:#x} atel_mode={atel_mode:#x}",
            wall_ms()
        );
    }
    ret
}

fn log_layout(e: &Exec, tag: &str, m: u32) {
    let (tick, upd) = tick_and_update(e);
    let mem = e.mem();
    let id = mem.read::<i16>(m + 4);
    let pos = mem.read::<i32>(m + 0xa0);
    let end = mem.read::<i32>(m + 0xa8);
    let ac = mem.read::<i32>(m + 0xac);
    let b4 = mem.read::<u32>(m + 0xb4);
    let start_ptr: u32 = mem.read(m + 0x94);
    let end_ptr: u32 = mem.read(m + 0x98);
    let end_byte = if end_ptr != 0 {
        mem.read::<u8>(end_ptr)
    } else {
        0xff
    };
    eprintln!(
        "ffxu msg-trace: {tag} tick={tick} upd={upd} ms={} w={id} pos={pos}/{end} ac={ac} b4={b4} start={start_ptr:#x} end={end_ptr:#x} end_b={end_byte:#04x}",
        wall_ms()
    );
}

fn on_layout(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let m = args.arg(Conv::Cdecl, 0);
    let ret = next.call(e, args);
    if e.is_main() {
        log_layout(e, "LAYOUT1", m);
    }
    ret
}

fn on_layout2(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let m = args.arg(Conv::Cdecl, 0);
    let ret = next.call(e, args);
    if e.is_main() {
        log_layout(e, "LAYOUT2", m);
    }
    ret
}

fn on_get_control_pad_status(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        let win = args.arg(Conv::Cdecl, 0);
        let mem = e.mem();
        let trig = mem.read::<u16>(TO_PAD_TRIG);
        if trig & 0x20 != 0 && win < 8 {
            let (tick, upd) = tick_and_update(e);
            let mw: u32 = mem.read(TO_MSG_WINDOWS + win * 4);
            let st2c = if mw != 0 { mem.read::<u16>(mw + 0x2c) } else { 0 };
            let st2e = if mw != 0 { mem.read::<u16>(mw + 0x2e) } else { 0 };
            let f_fc = if mw != 0 { mem.read::<u32>(mw + 0xfc) } else { 0 };
            let pos = if mw != 0 { mem.read::<i32>(mw + 0xa0) } else { 0 };
            let end = if mw != 0 { mem.read::<i32>(mw + 0xa8) } else { 0 };
            let action = if st2c != 2 { "DROP(2c!=2)" } else { "PASS" };
            eprintln!(
                "ffxu msg-trace: PAD_CTRL {action} tick={tick} upd={upd} ms={} w={win} trig={trig:#x} st2c={st2c} st2e={st2e} pos={pos}/{end} fn_fc={f_fc:#x}",
                wall_ms()
            );
        }
    }
    next.call(e, args)
}

fn on_func_pad_message_normal(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        let win = args.arg(Conv::Cdecl, 0);
        let mem = e.mem();
        let trig = mem.read::<u16>(TO_PAD_TRIG);
        if trig & 0x20 != 0 && win < 8 {
            let (tick, upd) = tick_and_update(e);
            let mw: u32 = mem.read(TO_MSG_WINDOWS + win * 4);
            let end_ptr = if mw != 0 { mem.read::<u32>(mw + 0x98) } else { 0 };
            let end_b = if end_ptr != 0 { mem.read::<u8>(end_ptr) } else { 0xff };
            eprintln!(
                "ffxu msg-trace: PAD_NORMAL_CONFIRM tick={tick} upd={upd} ms={} w={win} end_b={end_b:#04x} (advances_page={})",
                wall_ms(),
                end_b != 0
            );
        }
    }
    next.call(e, args)
}

fn on_msg_close_window(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let win = args.arg(Conv::Cdecl, 0);
    let ret = next.call(e, args);
    if e.is_main() && ret.eax != 0 {
        let (tick, upd) = tick_and_update(e);
        eprintln!(
            "ffxu msg-trace: CLOSE tick={tick} upd={upd} ms={} w={win}",
            wall_ms()
        );
    }
    ret
}

fn on_run_ctrl_workers(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let input = args.arg(Conv::Cdecl, 1);
    let event = args.arg(Conv::Cdecl, 0);
    let trace = e.is_main() && input != 0 && any_window_open(e);
    let (pad_before, b0_before) = if trace {
        let mem = e.mem();
        (mem.read::<u16>(ATEL_PAD_PRESSED), mem.read::<u8>(event))
    } else {
        (0, 0)
    };
    let ret = next.call(e, args);
    if trace {
        let mem = e.mem();
        let b0_after = mem.read::<u8>(event);
        if pad_before != 0 || (b0_before & 4) != 0 || (b0_after & 4) != 0 {
            let (tick, upd) = tick_and_update(e);
            eprintln!(
                "ffxu msg-trace: CTRL_WORKERS tick={tick} upd={upd} ms={} pad_atel={pad_before:#x} ctrl_b0={b0_before:#x}->{b0_after:#x}",
                wall_ms()
            );
        }
    }
    ret
}

fn on_control_message_window(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !e.is_main() {
        return ret;
    }
    let open = any_window_open(e);
    if open {
        TRACE_TAIL.store(2, Ordering::Relaxed);
    } else {
        let tail = TRACE_TAIL.load(Ordering::Relaxed);
        if tail == 0 {
            return ret;
        }
        TRACE_TAIL.store(tail - 1, Ordering::Relaxed);
    }
    let (tick, upd) = tick_and_update(e);
    let mem = e.mem();
    let bank = mem.read::<i8>(ATEL_BANK).clamp(0, 1).cast_unsigned();
    let scale0 = mem.read::<f32>(SCALE_PAIR);
    let scale1 = mem.read::<f32>(SCALE_PAIR + 4);
    let pad_h = mem.read::<u16>(TO_PAD_HELD);
    let pad_t = mem.read::<u16>(TO_PAD_TRIG);
    let pad_a = mem.read::<u16>(ATEL_PAD_PRESSED);
    let ctx: u32 = mem.read(SCRIPT_CONTEXT);
    let ctrl0 = if ctx != 0 { mem.read::<u8>(ctx) } else { 0 };
    let v_play = mem.read::<u32>(VOICE_PLAYING_FLAG);
    let v_wait = mem.read::<u32>(SOUND_WAIT_FLAG);
    let v_snd = mem.read::<u32>(SND_VOICE_FLAGS);
    for i in 0..8u32 {
        let aw = ATEL_MSG_WINDOWS + (u32::from(bank) * 8 + i) * ATEL_MSG_STRIDE;
        let atel_st = mem.read::<u16>(aw + 0x14);
        let atel_mode = mem.read::<u8>(aw + 0x1d);
        let atel_fl16 = mem.read::<u16>(aw + 0x16);
        let atel_fl32 = mem.read::<u32>(aw + 0x18);
        let ww: u32 = mem.read(TO_WINDOWS + i * 4);
        let win_st = if ww != 0 { mem.read::<i16>(ww + 8) } else { -1 };
        let mw: u32 = mem.read(TO_MSG_WINDOWS + i * 4);
        let msg_use = if mw != 0 { mem.read::<u16>(mw) } else { 0 };
        if atel_st == 0 && msg_use == 0 {
            continue;
        }
        let kind = if mw != 0 { mem.read::<u32>(mw + 8) } else { 0 };
        let fl_c = if mw != 0 { mem.read::<u16>(mw + 0xc) } else { 0 };
        let fl_12 = if mw != 0 { mem.read::<u16>(mw + 0x12) } else { 0 };
        let st2c = if mw != 0 { mem.read::<u16>(mw + 0x2c) } else { 0 };
        let st2e = if mw != 0 { mem.read::<u16>(mw + 0x2e) } else { 0 };
        let pos = if mw != 0 { mem.read::<i32>(mw + 0xa0) } else { 0 };
        let drawn = if mw != 0 { mem.read::<i32>(mw + 0xa4) } else { 0 };
        let end = if mw != 0 { mem.read::<i32>(mw + 0xa8) } else { 0 };
        let ac = if mw != 0 { mem.read::<i32>(mw + 0xac) } else { 0 };
        let b0 = if mw != 0 { mem.read::<i32>(mw + 0xb0) } else { 0 };
        let b4 = if mw != 0 { mem.read::<u32>(mw + 0xb4) } else { 0 };
        let end_ptr = if mw != 0 { mem.read::<u32>(mw + 0x98) } else { 0 };
        let end_b = if end_ptr != 0 { mem.read::<u8>(end_ptr) } else { 0xff };
        let fn114 = if mw != 0 { mem.read::<u32>(mw + 0x114) } else { 0 };
        eprintln!(
            "ffxu msg-trace: TICK tick={tick} upd={upd} ms={} w={i} a14={atel_st} amode={atel_mode:#x} afl={atel_fl16:#x}/{atel_fl32:#x} win8={win_st} use={msg_use} k={kind} c={fl_c} f12={fl_12} st2c={st2c} st2e={st2e} pos={pos}/{end} drawn={drawn} ac={ac} b0={b0} b4={b4} sc={scale0:.2}/{scale1:.2} eb={end_b:#04x} fn={fn114:#x} pad_h={pad_h:#x} pad_t={pad_t:#x} pad_a={pad_a:#x} ctrl0={ctrl0:#x} v={v_play}/{v_wait}/{v_snd}",
            wall_ms()
        );
    }
    ret
}
