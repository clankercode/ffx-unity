//! Movie PCM EOF workaround for the pinned host.

use std::cell::Cell;
use std::sync::{Mutex, MutexGuard, PoisonError};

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

/// Player memory as the hooks touch it: the executor's arena, or a test host's.
trait Words {
    fn word(&mut self, at: u32) -> u32;
    fn set_word(&mut self, at: u32, value: u32);
}

impl Words for Exec {
    fn word(&mut self, at: u32) -> u32 {
        self.mem().read(at)
    }

    fn set_word(&mut self, at: u32, value: u32) {
        self.mem().write(at, value);
    }
}

fn lock() -> MutexGuard<'static, ()> {
    PCM.lock().unwrap_or_else(PoisonError::into_inner)
}

fn init(e: &mut Exec, args: &Args, next: Next) -> Ret {
    reset(e, args.ecx);
    next.call(e, args)
}

/// A new stream: clear the stop flag before `createSound` reads its first chunks.
fn reset(w: &mut impl Words, player: u32) {
    w.set_word(player + STOP, 0);
}

fn read(e: &mut Exec, args: &Args, next: Next) -> Ret {
    pcm_read(e, args.ecx, |e| next.call(e, args)).unwrap_or(Ret::eax(0))
}

/// One PCM read: serialised with [`teardown`], skipped once the player has
/// stopped, and marked as the read whose own packet ring [`packet_taken`] watches.
fn pcm_read<W: Words, R>(w: &mut W, player: u32, original: impl FnOnce(&mut W) -> R) -> Option<R> {
    let _guard = lock();
    if w.word(player + STOP) == 1 {
        return None;
    }
    ACTIVE.set(Some(player));
    let ret = original(w);
    ACTIVE.set(None);
    Some(ret)
}

fn front(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    packet_taken(e, args.ecx, ret.eax);
    ret
}

/// After `CDataFrameQueue_Front(queue)` returned `packet` on this thread.
fn packet_taken(w: &mut impl Words, queue: u32, packet: u32) {
    finish_packet_read(w, ACTIVE.get(), queue, packet);
}

fn finish_packet_read(w: &mut impl Words, active_player: Option<u32>, queue: u32, packet: u32) {
    if packet == 0
        && let Some(player) = active_player.filter(|p| p + PACKETS == queue)
    {
        // Front returns null only when the packet ring is closed and drained.
        // AudioRead checks this flag in both loops; the unread tail is already
        // zeroed by ffx-host. Leave it set until the next AudioInit.
        w.set_word(player + STOP, 1);
    }
}

fn shutdown(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let close = |e: &mut Exec, queue: u32| {
        let queue = Args {
            ecx: queue,
            ..Args::default()
        };
        let _ = e.call(QUEUE_CLOSE, Conv::Thiscall, &queue);
    };
    teardown(e, args.ecx, close, |e| next.call(e, args))
}

/// Decoder teardown. Wake a read blocked in Front *before* acquiring the read
/// lock (`close` the packet ring; the original closes it again), wait for that
/// read to leave, stop later reads, then release the decoder and ring.
fn teardown<W: Words, R>(
    w: &mut W,
    player: u32,
    close: impl FnOnce(&mut W, u32),
    original: impl FnOnce(&mut W) -> R,
) -> R {
    close(w, player + PACKETS);
    let _guard = lock();
    w.set_word(player + STOP, 1);
    original(w)
}

#[cfg(test)]
mod tests;
