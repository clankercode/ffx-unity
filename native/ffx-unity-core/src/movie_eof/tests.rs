use std::sync::atomic::{AtomicBool, AtomicU32, Ordering::SeqCst};
use std::sync::mpsc;
use std::sync::{Arc, Condvar};
use std::time::Duration;

use ffx_bridge::{IMAGE_BASE, VecMem};
use ffx_graphic::host::{Conv as HostConv, Host};
use ffx_pcui::video::bridge::{
    self as video, BLOCKIN, PCM_READ, PCMOUT, QUEUE_FRONT as FRONT, QUEUE_POP, SYNTHESIS,
};

use super::*;

const PLAYER: u32 = 0x1000;
const OUT: u32 = 0x2000;
const WORK: u32 = 0x3000;
const PACKET: u32 = 0x3100;
/// Frames per channel the read callback asks for (`+0x2a4`), as `AudioInit` sets it.
const WANTED: u32 = 0x1000;
/// FMOD command 0x10, `iVoiceRead`.
const VOICE_READ: u32 = 0x10;
/// How long a read may take before the test calls it stuck.
const STUCK: Duration = Duration::from_secs(5);

/// The packet ring: packets left, closed (`CDataFrameQueue_Close`), and the
/// event a blocked `Front` waits on.
#[derive(Default)]
struct Ring {
    state: Mutex<(u32, bool)>,
    changed: Condvar,
    fronts: AtomicU32,
    /// Test only: ends a read the hook does not stop, so no thread outlives its test.
    abort: AtomicBool,
}

impl Ring {
    fn new(packets: u32, closed: bool) -> Arc<Self> {
        let ring = Arc::new(Self::default());
        *ring.state.lock().unwrap() = (packets, closed);
        ring
    }

    fn close(&self) {
        self.state.lock().unwrap().1 = true;
        self.changed.notify_all();
    }

    /// `CDataFrameQueue_Front`: the next packet; with none queued, waits for
    /// one unless the ring is closed (then null).
    fn front(&self) -> u32 {
        self.fronts.fetch_add(1, SeqCst);
        let mut s = self.state.lock().unwrap();
        loop {
            if s.0 > 0 {
                return PACKET;
            }
            if s.1 {
                return 0;
            }
            s = self.changed.wait(s).unwrap();
        }
    }

    fn pop(&self) {
        let mut s = self.state.lock().unwrap();
        s.0 = s.0.saturating_sub(1);
    }
}

/// A player whose decoder has nothing left (`vorbis_synthesis_pcmout` gives
/// 0) and whose packets never make a block, as at the movie's natural end.
struct Player {
    mem: VecMem,
    ring: Arc<Ring>,
    hooked: bool,
}

impl Player {
    fn new(ring: &Arc<Ring>, hooked: bool) -> Self {
        let mut mem = VecMem::new(PLAYER, 0x3200);
        mem.write(PLAYER + 0x2a4, WANTED);
        mem.write(PLAYER + 0x184, 2u32);
        // Never written by the original before a stop: the debug heap's fill.
        mem.write(PLAYER + STOP, 0xcdcd_cdcdu32);
        mem.write(PACKET, 4u32);
        Self {
            mem,
            ring: Arc::clone(ring),
            hooked,
        }
    }

    /// The read callback's `AudioRead` (the upstream port), through the hook
    /// when installed.
    fn pcm(&mut self) -> Option<u32> {
        if self.hooked {
            pcm_read(self, PLAYER, |p| video::audio_read(p, PLAYER, OUT, WORK))
        } else {
            Some(video::audio_read(self, PLAYER, OUT, WORK))
        }
    }
}

impl Words for Player {
    fn word(&mut self, at: u32) -> u32 {
        self.mem.read(at)
    }

    fn set_word(&mut self, at: u32, value: u32) {
        self.mem.write(at, value);
    }
}

impl Mem for Player {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) {
        self.mem.read_bytes(addr, out);
    }

    fn write_bytes(&mut self, addr: u32, data: &[u8]) {
        self.mem.write_bytes(addr, data);
    }

    fn image_base(&self) -> u32 {
        IMAGE_BASE
    }
}

impl Host for Player {
    fn call(&mut self, addr: u32, conv: HostConv, _: &[u32]) -> u32 {
        match (addr, conv) {
            (PCMOUT, _) => 0,
            (FRONT, HostConv::Thiscall(queue)) => {
                assert_eq!(queue, PLAYER + PACKETS);
                let packet = self.ring.front();
                if self.hooked {
                    packet_taken(self, queue, packet);
                }
                if self.ring.abort.load(SeqCst) {
                    self.set_word(PLAYER + STOP, 1);
                }
                packet
            }
            (QUEUE_POP, _) => {
                self.ring.pop();
                0
            }
            // Not a whole block yet: Vorbis wants more packets.
            (SYNTHESIS, _) => 1,
            (BLOCKIN | PCM_READ, _) => 0,
            _ => panic!("unexpected call {addr:#x}"),
        }
    }

    fn scratch(&mut self) -> u32 {
        0
    }
}

/// The FMOD manager thread at the movie's natural end: one
/// `EventSystem::update` (the movie's PCM read), then the command queue,
/// where the script has pushed a voice read. `Ok` with the read's result and
/// the commands served; `Err` with the `Front` calls made when the read was
/// still running after `wait` (it is then ended from outside and joined).
fn manager(mut player: Player, wait: Duration) -> Result<(Option<u32>, Vec<u32>), u32> {
    let ring = Arc::clone(&player.ring);
    let (push, commands) = mpsc::channel();
    push.send(VOICE_READ).unwrap();
    let (tx, rx) = mpsc::channel();
    let thread = std::thread::spawn(move || {
        let read = player.pcm();
        let served: Vec<u32> = commands.try_iter().collect();
        let _ = tx.send(());
        (read, served)
    });
    let done = rx.recv_timeout(wait).is_ok();
    let fronts = ring.fronts.load(SeqCst);
    ring.abort.store(true, SeqCst);
    let result = thread.join().expect("manager thread");
    if done { Ok(result) } else { Err(fronts) }
}

#[test]
fn a_dry_stream_ends_the_pcm_read_and_the_voice_read_is_served() {
    // Three packets left before EOF, the ring closed as `demux_loop` closes it.
    let ring = Ring::new(3, true);
    let (read, served) = manager(Player::new(&ring, true), STUCK).expect("the PCM read returned");
    // Non-looping with samples unwritten: 1 (the read callback drops it).
    // The unwritten tail stays the zeroes ffx-host fills the buffer with.
    assert_eq!(read, Some(1));
    assert_eq!(served, [VOICE_READ]);
    // Every packet was consumed before Front's null ended the read.
    assert_eq!(ring.fronts.load(SeqCst), 4);
    assert_eq!(ring.state.lock().unwrap().0, 0);
}

#[test]
fn a_stopped_stream_skips_reads_until_the_next_audio_init() {
    let ring = Ring::new(0, true);
    let mut player = Player::new(&ring, true);
    player.set_word(PLAYER + STOP, 1);
    assert_eq!(player.pcm(), None);
    assert_eq!(ring.fronts.load(SeqCst), 0);
    reset(&mut player, PLAYER);
    assert_eq!(player.word(PLAYER + STOP), 0);
    assert_eq!(player.pcm(), Some(1));
    assert_eq!(ring.fronts.load(SeqCst), 1);
}

#[test]
fn without_the_hook_a_dry_stream_traps_the_manager() {
    // The pinned host as it was: Front keeps returning null, the sample loop
    // never ends, and the voice read queued behind it is never served.
    let ring = Ring::new(0, true);
    let fronts = manager(Player::new(&ring, false), Duration::from_millis(200))
        .expect_err("the unhooked read spins");
    assert!(fronts > 100, "{fronts} Front calls");
}

#[test]
fn teardown_wakes_a_read_blocked_in_front_and_waits_for_it() {
    // An open ring with nothing queued: the read blocks in Front, as when the
    // game terminates the movie before the demuxer's EOF.
    let ring = Ring::new(0, false);
    let (tx, rx) = mpsc::channel();
    let mut reader = Player::new(&ring, true);
    let reading = std::thread::spawn(move || {
        let read = reader.pcm();
        let _ = tx.send(());
        read
    });
    while ring.fronts.load(SeqCst) == 0 {
        std::thread::yield_now();
    }
    assert!(rx.recv_timeout(Duration::from_millis(50)).is_err());

    let mut game = Player::new(&ring, true);
    let mut released = false;
    teardown(
        &mut game,
        PLAYER,
        |_, queue| {
            assert_eq!(queue, PLAYER + PACKETS);
            ring.close();
        },
        |p| {
            // The decoder is freed only after the read has left it.
            rx.recv_timeout(STUCK).expect("the blocked read returned first");
            assert_eq!(p.word(PLAYER + STOP), 1);
            released = true;
        },
    );
    assert!(released);
    assert_eq!(reading.join().unwrap(), Some(1));
}

#[test]
fn only_eof_in_the_active_pcm_read_stops_the_sample_loop() {
    let ring = Ring::new(0, false);
    let mut p = Player::new(&ring, true);
    finish_packet_read(&mut p, Some(PLAYER), PLAYER + PACKETS, PACKET);
    finish_packet_read(&mut p, Some(PLAYER), PLAYER, 0);
    finish_packet_read(&mut p, None, PLAYER + PACKETS, 0);
    assert_eq!(p.word(PLAYER + STOP), 0xcdcd_cdcd);
    finish_packet_read(&mut p, Some(PLAYER), PLAYER + PACKETS, 0);
    assert_eq!(p.word(PLAYER + STOP), 1);
}
