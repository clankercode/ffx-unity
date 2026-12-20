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
    /// `+0x4fc..=+0x4fe`: the battle place (group, kind, index) the actor's moves go to (lane B576).
    pub place: [i8; 3],
    /// `+0x10` (present in the battle) and `+0x6d4` (defense spot, 0xff none) (lane B576).
    pub present: u8,
    pub defense: u8,
    pub pos: [f32; 3],
    /// The character's own position (`Ch_GetPos`, chr `+0xc`), what `MsGetSummonerPos` reads; zeros without one.
    pub chr_pos: [f32; 3],
    /// What the position file holds for `place` (lane B576): the table's count for that kind
    /// (-1 bad group or kind) and the vector at that index (zeros when out of the table).
    pub table: (i32, [f32; 3]),
}

impl ActorState {
    /// Whether this state differs from `o` other than in its position.
    fn changed(&self, o: &Self) -> bool {
        (self.command, self.effect, self.cleanup, self.motion, self.mv, self.mv2, self.turn, self.adjust, self.e436, self.e435, self.df2)
            != (o.command, o.effect, o.cleanup, o.motion, o.mv, o.mv2, o.turn, o.adjust, o.e436, o.e435, o.df2)
            || (self.place, self.present, self.defense) != (o.place, o.present, o.defense)
    }

    fn line(&self, i: u32) -> String {
        format!(
            "a{i:x} cmd {} eff {} dea {} mot {} move {}/{} turn {} adj {} 436 {} 435 {} df2 {} place {:?} here {} def {} at ({:.1},{:.1},{:.1}) chr ({:.1},{:.1},{:.1}) table {} ({:.1},{:.1},{:.1})",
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
            self.place,
            self.present,
            self.defense,
            self.pos[0],
            self.pos[1],
            self.pos[2],
            self.chr_pos[0],
            self.chr_pos[1],
            self.chr_pos[2],
            self.table.0,
            self.table.1[0],
            self.table.1[1],
            self.table.1[2]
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
        place: [0x4fc, 0x4fd, 0x4fe].map(|o| b(o).cast_signed()),
        present: b(0x10),
        defense: b(0x6d4),
        pos: [f(0x3b0), f(0x3b4), f(0x3b8)],
        chr_pos: {
            let c: u32 = mem.read(a);
            let g = |o: u32| f32::from_bits(mem.read::<u32>(c.wrapping_add(ffx_chara::layout::POS + o)));
            if c == 0 { [0.0; 3] } else { [g(0), g(4), g(8)] }
        },
        table: place_table(mem, [0x4fc, 0x4fd, 0x4fe].map(|o| i32::from(b(o).cast_signed()))),
    }
}

/// Lane B576: a read-only mirror of `MsBtlGetPos`'s table lookup (ffx-battle pos.rs `locate`, kinds 2-10)
/// for the trace: the count of `kind`'s table in `group`'s record and the vector at `index` (zeros when
/// the index is outside it). Kinds 12-14 (a summoner) and the rest give (-1, zeros).
fn place_table(mem: &impl ffx_bridge::Mem, [group, kind, index]: [i32; 3]) -> (i32, [f32; 3]) {
    let file: u32 = ffx_battle::pos::bridge::POS_FILE.get(mem);
    let i8_at = |p: u32, o: u32| i32::from(mem.read::<i8>(p.wrapping_add(o)));
    if file == 0 || group < 0 || group >= i8_at(file, 1) {
        return (-1, [0.0; 3]);
    }
    let flat = mem.read::<u8>(file) != 0;
    if flat && kind != 3 {
        return (-1, [0.0; 3]);
    }
    let rec = file.wrapping_add(group.cast_unsigned() * if flat { 0x20 } else { 0x60 });
    let (count_at, table_at) = match kind {
        3 => (4, 0x10),
        6 => (4, 0x14),
        4 => (5, 0x18),
        7 => (5, 0x1c),
        5 => (6, 0x20),
        8 => (6, 0x24),
        _ => return (-1, [0.0; 3]),
    };
    let count = i8_at(rec, count_at);
    if index < 0 || index >= count {
        return (count, [0.0; 3]);
    }
    let o: u32 = mem.read(rec.wrapping_add(table_at));
    let p = o.wrapping_add(index.cast_unsigned() * 16).wrapping_add(file);
    let f = |k: u32| f32::from_bits(mem.read::<u32>(p.wrapping_add(k)));
    (count, [f(0), f(4), f(8)])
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

fn read_head(mem: &impl ffx_bridge::Mem) -> Head {
    Head {
        status: STATUS.get(mem),
        cue: COMMAND_CUE_COUNT.get(mem),
        summoner: ffx_battle::target::bridge::SUMMONER.get(mem),
        read_cue: ffx_battle::state::bridge::READ_CUE_LEVEL.get(mem),
        sep_trans: ffx_battle::state::bridge::SEP_TRANS.get(mem),
        dying: ffx_battle::damage_end::bridge::DYING_WAIT.get(mem),
        title: ffx_battle::state::bridge::TITLE_WINDOW.get(mem),
        numbers: ffx_battle::minor::bridge::NUMBERS_KIND1.get(mem),
        hold: ffx_battle::chr_damage::bridge::COMMAND_HOLD2.get(mem),
        turn_end: ffx_battle::action::bridge::TURN_END_ACTOR.get(mem),
    }
}

/// Lane B434 review: a hash of the battle's command state, the bytes the
/// trace logs (the [`Head`] and every battle actor's [`ActorState`] but its
/// position), plus the shown damage numbers. A battle at work changes some of
/// them within a second or two (a walk, a motion, a turn counter, a cue);
/// the stuck Evrae summon held all of them still. No allocation.
pub fn command_signature(mem: &impl ffx_bridge::Mem) -> u64 {
    let mut h = Fnv::default();
    let head = read_head(mem);
    h.bytes(&head.status.to_le_bytes());
    h.bytes(&head.cue.to_le_bytes());
    h.bytes(&head.summoner.to_le_bytes());
    h.bytes(&[head.read_cue, head.dying, head.numbers, head.turn_end]);
    h.bytes(&head.sep_trans.to_le_bytes());
    h.bytes(&head.hold.to_le_bytes());
    h.bytes(&[head.title[0].to_le_bytes()[0], head.title[1].to_le_bytes()[0]]);
    h.bytes(&[ffx_battle::minor::bridge::NUMBERS_SHOWN.get(mem)]);
    for i in 0..crate::battle::ACTORS {
        let a = read_actor(mem, i);
        h.bytes(&[a.command, a.effect, a.cleanup, a.motion, a.mv, a.mv2, a.turn, a.adjust, a.e436, a.e435, a.df2]);
    }
    h.0
}

/// FNV-1a, 64 bits.
struct Fnv(u64);

impl Default for Fnv {
    fn default() -> Self {
        Self(0xcbf2_9ce4_8422_2325)
    }
}

impl Fnv {
    fn bytes(&mut self, b: &[u8]) {
        for &x in b {
            self.0 = (self.0 ^ u64::from(x)).wrapping_mul(0x0000_0100_0000_01b3);
        }
    }
}

/// Lane B434 review: how long the battle's [`command_signature`] has held,
/// in host updates (0 outside a battle). Kept by [`observe_stillness`], read
/// by the load's forced end (`battle::force_end_rule`).
#[derive(Debug, Default)]
pub struct Stillness {
    sig: Option<u64>,
    since: u32,
    update: u32,
}

impl Stillness {
    /// Takes one update's signature (`None` outside a battle).
    pub fn note(&mut self, sig: Option<u64>) {
        self.update = self.update.wrapping_add(1);
        if sig.is_none() || sig != self.sig {
            self.sig = sig;
            self.since = self.update;
        }
    }

    /// Updates since the signature last changed.
    #[must_use]
    pub fn still(&self) -> u32 {
        self.update.wrapping_sub(self.since)
    }
}

static STILL: std::sync::atomic::AtomicU32 = std::sync::atomic::AtomicU32::new(0);

/// The battle's command state's still updates now ([`Stillness::still`]).
#[must_use]
pub fn still_updates() -> u32 {
    STILL.load(std::sync::atomic::Ordering::Acquire)
}

/// Lane B434 review: keeps [`still_updates`] each update (always on: about
/// 0x1f × 11 bytes read in a battle, nothing outside one, no allocation).
/// Pause and frame steps run no update, so they add nothing.
pub fn observe_stillness(shared: &Arc<Shared>) {
    let weak = Arc::downgrade(shared.arena());
    let state = Mutex::new(Stillness::default());
    shared.observers.add(Arc::new(move |_| {
        let Some(arena) = weak.upgrade() else { return };
        let mem = ffx_host::arena::ArenaMem { arena };
        let in_battle = STATUS.get(&mem) != 0 && CHR_TOP.get(&mem) != 0;
        let mut s = state.lock().unwrap_or_else(PoisonError::into_inner);
        s.note(in_battle.then(|| command_signature(&mem)));
        STILL.store(s.still(), std::sync::atomic::Ordering::Release);
    }));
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
        let head = read_head(&mem);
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

#[cfg(test)]
mod tests {
    use super::*;
    use crate::battle::FORCE_END_STILL_UPDATES;

    #[test]
    fn a_battle_at_work_never_reaches_the_force_end_bound() {
        // lane B434 review: the longest spans without a traced change in a kami00 summon at x1 (u255-u327 the
        // summoner's walk, u472-u745 the aeon's entrance held its effect phase, which ms_effect_check refuses
        // anyway) were 81 and 86 updates between command changes; the signature changes on each
        let mut s = Stillness::default();
        let mut worst = 0;
        for (sig, gap) in (1u64..).zip([81u32, 86, 1, 1, 30, 86, 81]) {
            for _ in 0..gap {
                s.note(Some(sig));
                worst = worst.max(s.still());
            }
        }
        assert!(worst < FORCE_END_STILL_UPDATES, "{worst}");
    }

    #[test]
    fn a_held_battle_reaches_the_bound_and_a_change_restarts_it() {
        let mut s = Stillness::default();
        for _ in 0..=FORCE_END_STILL_UPDATES {
            s.note(Some(7));
        }
        assert!(s.still() >= FORCE_END_STILL_UPDATES);
        s.note(Some(8));
        assert_eq!(s.still(), 0, "any change starts the count again");
    }

    #[test]
    fn outside_a_battle_nothing_is_still() {
        let mut s = Stillness::default();
        for _ in 0..500 {
            s.note(None);
        }
        assert_eq!(s.still(), 0, "a field or title never counts");
        s.note(Some(0));
        assert_eq!(s.still(), 0, "the first battle update starts a count");
    }
}
