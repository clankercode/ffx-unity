//! Movie PCM EOF workaround for the pinned host.

use std::cell::Cell;
use std::sync::Mutex;

use ffx_bridge::Mem;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

const PACKETS: u32 = 0x80;
const STOP: u32 = 0xd8;
const AUDIO_INIT: u32 = 0x00a2_73b0;
const AUDIO_READ: u32 = 0x00a2_7170;
const AUDIO_SHUTDOWN: u32 = 0x00a2_78f0;
const QUEUE_FRONT: u32 = 0x00a3_dd90;
const QUEUE_CLOSE: u32 = 0x00a3_dea0;

thread_local! { static ACTIVE: Cell<Option<u32>> = const { Cell::new(None) }; }
// The host's asynchronous PCM read can still use the decoder when the game
// calls Sound::release. Do not let shutdown free it beneath that read.
static PCM: Mutex<()> = Mutex::new(());

pub fn register(table: &mut Table) {
    for (at, hook) in [
        (AUDIO_INIT, Link::Rust(init)),
        (AUDIO_READ, Link::Rust(read)),
        (QUEUE_FRONT, Link::Rust(front)),
        (AUDIO_SHUTDOWN, Link::Rust(shutdown)),
    ] {
        assert!(table.chain(at, hook), "missing movie audio port {at:#x}");
    }
}

fn init(e: &mut Exec, args: &Args, next: Next) -> Ret {
    e.mem().write(args.ecx + STOP, 0u32);
    next.call(e, args)
}

fn read(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let _guard = PCM
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner);
    if e.mem().read::<u32>(args.ecx + STOP) == 1 {
        return Ret::eax(0);
    }
    ACTIVE.set(Some(args.ecx));
    let ret = next.call(e, args);
    ACTIVE.set(None);
    ret
}

fn front(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    finish_packet_read(&mut e.mem(), ACTIVE.get(), args.ecx, ret.eax);
    ret
}

fn finish_packet_read(mem: &mut impl Mem, active_player: Option<u32>, queue: u32, packet: u32) {
    if packet == 0
        && let Some(player) = active_player.filter(|p| p + PACKETS == queue)
    {
        // Front returns null only when the packet ring is closed and drained.
        // AudioRead checks this flag in both loops; the unread tail is already
        // zeroed by ffx-host. Leave it set until the next AudioInit.
        mem.write(player + STOP, 1u32);
    }
}

fn shutdown(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let player = args.ecx;
    // Wake a read blocked in Front *before* acquiring the read lock. The
    // original closes the queue again, then releases the decoder and ring.
    let queue = Args {
        ecx: player + PACKETS,
        ..Args::default()
    };
    let _ = e.call(QUEUE_CLOSE, Conv::Thiscall, &queue);
    let _guard = PCM
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner);
    e.mem().write(player + STOP, 1u32);
    next.call(e, args)
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_bridge::VecMem;

    #[test]
    fn only_eof_in_the_active_pcm_read_stops_the_sample_loop() {
        let player = 0x1000;
        let mut mem = VecMem::new(player, 0x300);
        mem.write(player + STOP, 0xcdcd_cdcdu32);
        finish_packet_read(&mut mem, Some(player), player + PACKETS, 0x2000);
        finish_packet_read(&mut mem, Some(player), player, 0);
        finish_packet_read(&mut mem, None, player + PACKETS, 0);
        assert_eq!(mem.read::<u32>(player + STOP), 0xcdcd_cdcd);
        finish_packet_read(&mut mem, Some(player), player + PACKETS, 0);
        assert_eq!(mem.read::<u32>(player + STOP), 1);
    }
}
