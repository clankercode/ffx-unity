//! Opt-in FMOD diagnostics. Disabled runs install no hooks.

use std::sync::atomic::{AtomicU32, Ordering::Relaxed};

use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

const PUSH: u32 = 0x006f_a300;
const TICK: u32 = 0x006f_a700;
const DRAIN: u32 = 0x006f_a7e0;
const RING: u32 = 0x00ce_8458;
const VOICE_READ: u32 = 0x0070_7dc0;
const VOICE_START: u32 = 0x0070_b5c0;
const EVENT_GET_STATE: u32 = 0x0094_8ca6;
const SYNC: u32 = 0x006f_a500;
const PCM: u32 = 0x00a2_7170;
const FRONT: u32 = 0x00a3_dd90;
const SHUTDOWN: u32 = 0x00a2_78f0;

static ZERO_FRONT: AtomicU32 = AtomicU32::new(0);

pub fn register(table: &mut Table) {
    if !std::env::var("FFXU_FMOD_TRACE").is_ok_and(|value| value == "1") {
        return;
    }
    for (at, link) in [
        (PUSH, Link::Rust(push)),
        (TICK, Link::Rust(tick)),
        (DRAIN, Link::Rust(drain)),
        (VOICE_READ, Link::Rust(voice_read)),
        (VOICE_START, Link::Rust(voice_start)),
        (SYNC, Link::Rust(sync)),
        (PCM, Link::Rust(pcm)),
        (FRONT, Link::Rust(front)),
        (SHUTDOWN, Link::Rust(shutdown)),
    ] {
        if !table.chain(at, link) {
            note(format!("no port at {at:#x}"));
        }
    }
}

fn arg(args: &Args, i: usize) -> u32 {
    args.stack.get(i).copied().unwrap_or(0)
}

fn note(message: String) {
    eprintln!("ffxu fmod trace: {message}");
}

fn cursors(e: &Exec, mgr: u32) -> (u32, u32) {
    (e.mem().read(mgr + 0x2c), e.mem().read(mgr + 0x28))
}

fn queue(e: &Exec, mgr: u32, where_: &str) {
    let (head, tail) = cursors(e, mgr);
    let mem = e.mem();
    let next = if head < 150 && head != tail {
        Some(mem.read::<u32>(RING + head * 20))
    } else {
        None
    };
    let sync = (mem.read::<u8>(mgr + 0x44) == 0).then(|| mem.read::<u32>(mgr + 0x30));
    note(format!(
        "t{} {where_} head={head} tail={tail} next={next:x?} sync={sync:x?}",
        e.id
    ));
}

fn push(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let cmd = arg(args, 0);
    let voice = matches!(cmd, 0x10 | 0x0f);
    if voice {
        queue(e, args.ecx, &format!("push {cmd:#x} in"));
    }
    let ret = next.call(e, args);
    if voice {
        queue(e, args.ecx, &format!("push {cmd:#x} out"));
    }
    ret
}

fn sync(e: &mut Exec, args: &Args, next: Next) -> Ret {
    queue(e, args.ecx, &format!("sync {:?} in", args.stack.first()));
    let ret = next.call(e, args);
    queue(e, args.ecx, "sync out");
    ret
}

fn tick(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let (head, tail) = cursors(e, args.ecx);
    let busy = head != tail || e.mem().read::<u8>(args.ecx + 0x44) == 0;
    if busy {
        queue(e, args.ecx, "tick in");
    }
    let ret = next.call(e, args);
    if busy {
        queue(e, args.ecx, "tick out");
    }
    ret
}

fn drain(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let (head, tail) = cursors(e, args.ecx);
    let busy = head != tail || e.mem().read::<u8>(args.ecx + 0x44) == 0;
    if busy {
        queue(e, args.ecx, "serve_sync/drain in");
    }
    let ret = next.call(e, args);
    if busy {
        queue(e, args.ecx, "serve_sync/drain out");
    }
    ret
}

fn voice_read(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let id: u32 = e.mem().read(arg(args, 1));
    note(format!("t{} voice read {id:#x} entered", e.id));
    let ret = next.call(e, args);
    let voice: u32 = e.mem().read(arg(args, 0) + 0x10);
    if voice != 0 {
        let event: u32 = e.mem().read(voice + 0x14);
        let state = event_state(e, event);
        note(format!(
            "t{} voice read {id:#x} returned: event={event:#x} state={state:x?}",
            e.id
        ));
    }
    ret
}

fn event_state(e: &mut Exec, event: u32) -> Option<u32> {
    if event == 0 {
        return None;
    }
    let out = e.alloc(4);
    if out == 0 {
        return None;
    }
    let state = e
        .call_stdcall(EVENT_GET_STATE, &[event, out])
        .is_ok_and(|result| result == 0)
        .then(|| e.mem().read(out));
    e.release(out);
    state
}

fn voice_start(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let event: u32 = e.mem().read(args.ecx + 0x14);
    let ret = next.call(e, args);
    let playing: u32 = e.mem().read(args.ecx + 0x40);
    let pending: u32 = e.mem().read(args.ecx + 0x58);
    note(format!(
        "t{} voice start: event={event:#x} playing={playing} pending={pending}",
        e.id
    ));
    ret
}

fn pcm(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let p = args.ecx;
    note(format!("t{} movie pcm enter {p:#x}", e.id));
    let ret = next.call(e, args);
    note(format!("t{} movie pcm exit {p:#x}", e.id));
    ret
}

fn front(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    let queue = args.ecx;
    if ret.eax == 0 && ZERO_FRONT.swap(queue, Relaxed) != queue {
        note(format!(
            "t{} packet front returned null queue={queue:#x} running={}",
            e.id,
            e.mem().read::<u8>(queue + 0x2c)
        ));
    }
    ret
}

fn shutdown(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let p = args.ecx;
    note(format!(
        "t{} movie audio shutdown {p:#x} stopped={} packet_queue={:#x}",
        e.id,
        e.mem().read::<u32>(p + 0xd8),
        p + 0x80
    ));
    let ret = next.call(e, args);
    note(format!(
        "t{} movie audio shutdown complete stopped={}",
        e.id,
        e.mem().read::<u32>(p + 0xd8)
    ));
    ret
}
