// SPDX-License-Identifier: MIT OR Apache-2.0
//! Lane B434 (evrae-summon-stuck): an opt-in command-state trace of the
//! battle's actors (`--summon-trace`), for finding what a summon (or any
//! command) waits for. Each update it reads, for actors 0..0x12, the command
//! state `+0xdf0`, the effect state `+0xdfb`, the clean-up kind `+0xdea`, the
//! motion-running flag `+0x432`, the move kind `+0x415` (and `+0x418`), the
//! turn counter `+0x42e`, the stand flags `+0x508`/`+0x436`/`+0x435` and the
//! position `+0x3b0`; and the battle's status, command cue count and
//! summoner. A line is logged when any of those (but the position) changes,
//! and the positions of moving actors every 30 updates. Off: nothing is
//! registered.

use std::sync::{Arc, Mutex, PoisonError};

use ffx_battle::actor::bridge::{CHR_TOP, ms_get_chr};
use ffx_battle::state::bridge::{COMMAND_CUE_COUNT, STATUS};
use ffx_host::exec::Shared;

/// The actors traced: the party (0..7), the aeons (7..0x12).
const ACTORS: u32 = 0x12;

/// One actor's traced bytes.
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct ActorState {
    pub command: u8,
    pub effect: u8,
    pub cleanup: u8,
    pub motion: u8,
    pub mv: u8,
    pub mv2: u8,
    pub turn: u8,
    pub adjust: u8,
    pub e436: u8,
    pub e435: u8,
    pub df2: u8,
    pub pos: [f32; 3],
}

impl ActorState {
    /// Whether this state differs from `o` other than in its position.
    fn changed(&self, o: &Self) -> bool {
        (self.command, self.effect, self.cleanup, self.motion, self.mv, self.mv2, self.turn, self.adjust, self.e436, self.e435, self.df2)
            != (o.command, o.effect, o.cleanup, o.motion, o.mv, o.mv2, o.turn, o.adjust, o.e436, o.e435, o.df2)
    }

    fn line(&self, i: u32) -> String {
        format!(
            "a{i:x} cmd {} eff {} dea {} mot {} move {}/{} turn {} adj {} 436 {} 435 {} df2 {} at ({:.1},{:.1},{:.1})",
            self.command,
            self.effect,
            self.cleanup,
            self.motion,
            self.mv,
            self.mv2,
            self.turn,
            self.adjust,
            self.e436,
            self.e435,
            self.df2,
            self.pos[0],
            self.pos[1],
            self.pos[2]
        )
    }
}

/// Reads actor `i`'s traced bytes.
pub fn read_actor(mem: &impl ffx_bridge::Mem, i: u32) -> ActorState {
    let a = ms_get_chr(mem, i);
    let b = |o: u32| mem.read::<u8>(a.wrapping_add(o));
    let f = |o: u32| f32::from_bits(mem.read::<u32>(a.wrapping_add(o)));
    ActorState {
        command: b(0xdf0),
        effect: b(0xdfb),
        cleanup: b(0xdea),
        motion: b(0x432),
        mv: b(0x415),
        mv2: b(0x418),
        turn: b(0x42e),
        adjust: b(0x508),
        e436: b(0x436),
        e435: b(0x435),
        df2: b(0xdf2),
        pos: [f(0x3b0), f(0x3b4), f(0x3b8)],
    }
}

/// The battle-wide bytes the trace logs: status, command cue count,
/// summoner, and the waits `MsBattleProcess_ChrDamage` checks before it
/// lands a command's hits (read cue level, sound transfers, dying wait,
/// title window, kind-1 numbers, command hold, turn-end actor).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
struct Head {
    status: i8,
    cue: i8,
    summoner: i8,
    read_cue: u8,
    sep_trans: u32,
    dying: u8,
    title: [i8; 2],
    numbers: u8,
    hold: u32,
    turn_end: u8,
}

#[derive(Default)]
struct Trace {
    last: Vec<ActorState>,
    head: Head,
    update: u64,
}

/// Whether the trace is asked for: the player argument `--summon-trace` (the
/// test boxes pass player arguments, not environment) or `FFXU_SUMMON_TRACE=1`.
#[must_use]
pub fn enabled() -> bool {
    std::env::args_os().any(|a| a == "--summon-trace")
        || std::env::var("FFXU_SUMMON_TRACE").is_ok_and(|v| v == "1")
}

/// Registers the trace's observer when [`enabled`].
pub fn observe(shared: &Arc<Shared>) {
    if !enabled() {
        return;
    }
    let weak = Arc::downgrade(shared.arena());
    let trace = Mutex::new(Trace::default());
    shared.observers.add(Arc::new(move |_| {
        let Some(arena) = weak.upgrade() else { return };
        let mem = ffx_host::arena::ArenaMem { arena };
        let mut t = trace.lock().unwrap_or_else(PoisonError::into_inner);
        t.update += 1;
        let status = STATUS.get(&mem);
        if status == 0 || CHR_TOP.get(&mem) == 0 {
            t.last.clear();
            return;
        }
        let head = Head {
            status,
            cue: COMMAND_CUE_COUNT.get(&mem),
            summoner: ffx_battle::target::bridge::SUMMONER.get(&mem),
            read_cue: ffx_battle::state::bridge::READ_CUE_LEVEL.get(&mem),
            sep_trans: ffx_battle::state::bridge::SEP_TRANS.get(&mem),
            dying: ffx_battle::damage_end::bridge::DYING_WAIT.get(&mem),
            title: ffx_battle::state::bridge::TITLE_WINDOW.get(&mem),
            numbers: ffx_battle::minor::bridge::NUMBERS_KIND1.get(&mem),
            hold: ffx_battle::chr_damage::bridge::COMMAND_HOLD2.get(&mem),
            turn_end: ffx_battle::action::bridge::TURN_END_ACTOR.get(&mem),
        };
        if head != t.head {
            t.head = head;
            eprintln!(
                "ffxu summon-trace u{}: status {} cue {} summoner {} read-cue {} sep {} dying {} title {:?} numbers {} hold {} turn-end {}",
                t.update, head.status, head.cue, head.summoner, head.read_cue, head.sep_trans, head.dying,
                head.title, head.numbers, head.hold, head.turn_end
            );
        }
        if t.last.len() != ACTORS as usize {
            t.last = vec![ActorState::default(); ACTORS as usize];
        }
        let periodic = t.update % 30 == 0;
        for i in 0..ACTORS {
            let now = read_actor(&mem, i);
            let k = i as usize;
            if now.changed(&t.last[k]) || (periodic && now.mv != 0) {
                eprintln!("ffxu summon-trace u{}: {}", t.update, now.line(i));
            }
            t.last[k] = now;
        }
    }));
}
