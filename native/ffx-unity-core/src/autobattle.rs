// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B432, smart-autobattle): native battle-pad hooks, enemy/command/reserve inspection,
// and single-turn action/swap submission for Lua Mod API 31 (`ffxu.autobattle`).

//! Native side of Smarter Autobattle (lane B432, API 31).
//!
//! When override mode is off (the default) or F4 auto-battle (`0x0133_d6e0`) is 0,
//! every hook passes straight through to the game's original ported pad handler with
//! a single atomic load.
//!
//! When override mode is on and `0x0133_d6e0 == 1`:
//! - All eight battle pad handlers (`TOBtlGetMainPad`, `TOBtlGetStdPad`,
//!   `TOBtlGetLeftPad`, `TOBtlGetRightPad`, `TOBtlGetChangePad`,
//!   `TOGetPadStatusPrepare`, `TOWaitBtlWinInputGil`, `TOBtlGetTargetPad`) are
//!   intercepted so the game's own auto-battle routine never fires unasked.
//! - Each party command turn assigns a monotonically increasing `turn_seq` and
//!   exposes the live battle inspection record (`"FXAB"` via `ffxu_autobattle_state`):
//!   active actor (and strength/magic), CTB order, enemy traits (flying `+0x505`,
//!   armored `+0x5b8` bit 0, stealable spoils, treasure chest `m211` `0x10d3`,
//!   evasion `+0x5ae`, steal count `+0xdeb`, elemental affinities `+0x5da..+0x5dd`),
//!   reserve party members (can_act, can_steal, can_mug, hp_pct) and `swap_allowed`,
//!   and the actor's full menu command catalog (main menu, submenus, left page,
//!   and skip/Defend, with `is_steal`, `is_multi`, `is_damaging`, `is_heal`, `power`, `formula`).
//! - The controlling mod submits at most one decision per `turn_seq` via
//!   `ffxu_autobattle_submit`:
//!   - `MODE_FALLBACK (0)`: runs the game's exact auto-battle choice (identical to
//!     vanilla `TOBtlGetMainPad` + `TOBtlGetTargetPad`).
//!   - `MODE_DEFEND (1)`: executes the actor's skip/Defend command (`MsMenuGetChrSkipCommand`).
//!   - `MODE_COMMAND (2)`: drives the game's own `TOBtlSetNextAction` through the
//!     optional parent submenu and target window (`MsSetBtlTarget` + `0x3115` confirm).
//!   - `MODE_SWAP (3)`: swaps in reserve member `target_actor` through the game's own
//!     Change window (`0x3002` -> `TOBtlGetChangePad`).
//! - Turning F4 off (`0x0133_d6e0 == 0`) or disabling override immediately clears any
//!   pending submission and hands control back to the game with zero held inputs.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::actor::bridge::{CHR_TOP, ms_get_chr};
use ffx_battle::state::bridge::STATUS;
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next, Shared};
use ffx_host::table::{Args, Link, Ret, Table};

use crate::battle::{ACTORS, FIRST_MONSTER, Overlay, Source};

/// Binary header magic, version, and sizes (`native/include/ffx_unity_battle.h`).
pub const MAGIC: u32 = u32::from_le_bytes(*b"FXAB");
pub const VERSION: u16 = 1;
pub const HEADER: usize = 28;
pub const ENEMY_RECORD: usize = 14;
pub const CTB_RECORD: usize = 4;
pub const CMD_RECORD: usize = 12;
pub const RESERVE_RECORD: usize = 4;

/// Header flag bits (byte 16).
pub const FLAG_IN_BATTLE: u8 = 1 << 0;
pub const FLAG_AUTO_BATTLE: u8 = 1 << 1;
pub const FLAG_OVERRIDE_ACTIVE: u8 = 1 << 2;
pub const FLAG_TURN_READY: u8 = 1 << 3;
pub const FLAG_COMMAND_MISSED: u8 = 1 << 4;
pub const FLAG_IN_FLIGHT: u8 = 1 << 5;
pub const FLAG_SWAP_ALLOWED: u8 = 1 << 6;

/// Enemy trait bits (enemy record byte 1).
pub const TRAIT_FLYING: u8 = 1 << 0;
pub const TRAIT_ARMORED: u8 = 1 << 1;
pub const TRAIT_STEALABLE: u8 = 1 << 2;
pub const TRAIT_CHEST: u8 = 1 << 3;

/// Treasure Chest monster ID (`m211`, lane B419 `MimicLookSelfTest`).
pub const MONSTER_TREASURE_CHEST: u16 = 0x10d3;

/// Command flag bits (command record byte 5).
pub const CMD_USABLE: u8 = 1 << 0;
pub const CMD_IS_ITEM: u8 = 1 << 1;
pub const CMD_IS_OVERDRIVE: u8 = 1 << 2;
pub const CMD_IS_DEFEND: u8 = 1 << 3;
pub const CMD_IS_STEAL: u8 = 1 << 4;
pub const CMD_IS_MULTI: u8 = 1 << 5;
pub const CMD_IS_DAMAGING: u8 = 1 << 6;
pub const CMD_IS_HEAL: u8 = 1 << 7;

/// Reserve member flag bits (reserve record byte 1).
pub const RES_DEAD: u8 = 1 << 0;
pub const RES_STONE: u8 = 1 << 1;
pub const RES_CAN_ACT: u8 = 1 << 2;
pub const RES_CAN_STEAL: u8 = 1 << 3;
pub const RES_CAN_MUG: u8 = 1 << 4;

/// Window kind markers in the command catalog.
pub const KIND_MAIN: u8 = 0;
pub const KIND_LEFT: u8 = 0x0c;
pub const KIND_DEFEND: u8 = 0xf0;

/// Submission modes for `ffxu_autobattle_submit`.
pub const MODE_FALLBACK: u32 = 0;
pub const MODE_DEFEND: u32 = 1;
pub const MODE_COMMAND: u32 = 2;
pub const MODE_SWAP: u32 = 3;

/// Default target sentinel (let the game's own target cursor pick).
pub const TARGET_DEFAULT: u8 = 0xff;
pub const NO_ACTOR: u8 = 0xff;

/// Limits on exported lists.
pub const MAX_ENEMIES: usize = 8;
pub const MAX_CTB: usize = 16;
pub const MAX_COMMANDS: usize = 256;
pub const MAX_RESERVE: usize = 8;

/// Game addresses (`upstream/ffx-rust`, `ffx.sym`).
const AUTO_BATTLE: u32 = 0x0133_d6e0;
#[cfg(test)]
const AUTO_FLAG: u32 = 0x0133_d6e4;
const COMMAND_MISSED: u32 = 0x0133_d6ec;
const BTL_WINDOW_CHR: u32 = 0x023c_c088;
const BTL_WINDOW_OPEN: u32 = 0x023c_c08c;
const BTL_ACTION_DEPTH: u32 = 0x023c_c092;
const BTL_COMMAND_REC: u32 = 0x023c_c040;
const BTL_HELP_WIN: u32 = 0x0133_c93c;
const BTL_LEVELS: u32 = 0x0133_c950;
const BTL_LEVEL_SIZE: u32 = 0xf0;
const SCROLL_DONE: u32 = 0x0089_8e40;
const STEAL_RULE: u32 = 0x0112_a910;
const CTB_BASE: u32 = 0x0112_a94c;
const CHANGE_COUNT: u32 = 0x0134_080c;

const ACTION_CHR: u32 = 0x0133_d0d0;
const TARGET_MODE: u32 = 0x0133_d0e0;
const TARGET_SEL_MASK: u32 = 0x0133_d178;
const TARGET_PARTY_COUNT: u32 = 0x0133_d17c;
const TARGET_PARTY_LIST: u32 = 0x0133_d180;
const TARGET_MONSTER_COUNT: u32 = 0x0133_d1d0;
const TARGET_MONSTER_LIST: u32 = 0x0133_d1d4;
const TARGET_CHR: u32 = 0x0133_d1f4;
const TARGET_COUNT: u32 = 0x0133_d1f6;
const TARGET_LIST_PTR: u32 = 0x0133_d1f8;
const TARGET_INDEX: u32 = 0x0133_d1fc;
const TARGET_SWITCHABLE: u32 = 0x0133_d1fe;
const TARGET_SIDE: u32 = 0x0133_d200;

/// Ported battle pad handlers we chain on (`ffx-hook/src/ported/system.rs`).
pub const HOOK_MAIN_PAD: u32 = 0x0089_c900;
pub const HOOK_STD_PAD: u32 = 0x0089_cde0;
pub const HOOK_TARGET_PAD: u32 = 0x0089_d390;
pub const HOOK_PREPARE_PAD: u32 = 0x0089_d610;
pub const HOOK_CHANGE_PAD: u32 = 0x008a_2160;
pub const HOOK_LEFT_PAD: u32 = 0x008a_22f0;
pub const HOOK_RIGHT_PAD: u32 = 0x008a_2690;
pub const HOOK_GIL_PAD: u32 = 0x008a_87d0;

/// Callees invoked on the game thread via `exec.call_cdecl`.
const FN_CHECK_CMD_USE: u32 = 0x0089_aca0;
const FN_SET_NEXT_ACTION: u32 = 0x0089_a330;
const FN_SET_PREV_ACTION: u32 = 0x0089_a630;
const FN_SET_BTL_TARGET: u32 = 0x0079_2de0;
const FN_RESET_BTL_TARGET: u32 = 0x0079_2a40;
const FN_GET_SKIP_CMD: u32 = 0x0078_fb80;
const FN_SET_BTL_COMMAND: u32 = 0x0079_2d60;
const FN_CLOSE_BTL_WINDOW: u32 = 0x0089_ade0;
const FN_SEQ_INIT_ALL_SCENE: u32 = 0x008a_e5a0;
#[cfg(test)]
const FN_FORCE_AUTO_OFF: u32 = 0x0078_71f0;
const FN_GET_SAVE_CHR_SUMMON: u32 = 0x0078_4ff0;

/// Party swap command ID (`TOBtlGetMainPad` / `TOBtlGetSidePad`).
const CMD_CHANGE: u32 = 0x3002;

/// Overlay scratch frame for read-only command catalog inspection (matches `battle.rs`).
const CHECK_FRAME: u32 = 0xfe00_2000;

/// Safety tick cap for an in-flight multi-step submission before falling back.
const MAX_FLIGHT_TICKS: u32 = 45;

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct EnemyTrait {
    pub index: u8,
    pub traits: u8,
    pub monster_id: u16,
    pub evasion: u8,
    pub steal_count: u8,
    pub steal_chance: u8,
    pub elem_weak: u8,
    pub elem_absorb: u8,
    pub elem_immune: u8,
    pub elem_half: u8,
    pub steal_common: u16,
}

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct CtbEntry {
    pub actor: u8,
    pub ticks: u16,
}

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct CommandEntry {
    pub id: u16,
    pub parent_id: u16,
    pub window_kind: u8,
    pub flags: u8,
    pub mp_cost: u16,
    pub item_count: u16,
    pub power: u8,
    pub formula: u8,
}

#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct ReserveEntry {
    pub index: u8,
    pub flags: u8,
    pub hp_pct: u8,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct State {
    pub update: u32,
    pub turn_seq: u32,
    pub in_battle: bool,
    pub auto_battle: bool,
    pub override_active: bool,
    pub turn_ready: bool,
    pub command_missed: bool,
    pub in_flight: bool,
    pub swap_allowed: bool,
    pub actor: u8,
    pub depth: i8,
    pub window_kind: u8,
    pub actor_str: u8,
    pub actor_mag: u8,
    pub enemies: Vec<EnemyTrait>,
    pub ctb: Vec<CtbEntry>,
    pub commands: Vec<CommandEntry>,
    pub reserve: Vec<ReserveEntry>,
}

impl Default for State {
    fn default() -> Self {
        Self {
            update: 0,
            turn_seq: 0,
            in_battle: false,
            auto_battle: false,
            override_active: false,
            turn_ready: false,
            command_missed: false,
            in_flight: false,
            swap_allowed: false,
            actor: NO_ACTOR,
            depth: -1,
            window_kind: 0,
            actor_str: 0,
            actor_mag: 0,
            enemies: Vec::new(),
            ctb: Vec::new(),
            commands: Vec::new(),
            reserve: Vec::new(),
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum FlightStage {
    /// Waiting to unwind to depth 0 (if player opened a submenu before F4) and submit the main entry.
    NeedMain,
    /// Waiting for depth 1 submenu pad handler to select `cmd_id`.
    NeedSub,
    /// Waiting for Change window (`TOBtlGetChangePad`) to select reserve member `target_actor`.
    NeedSwap,
    /// Waiting for target pad handler to pick `target_actor` and confirm (`0x3115`).
    NeedTarget,
    /// Done for this turn (waiting for `g_BtlWindowOpen` to clear).
    Done,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct PendingAction {
    pub turn_seq: u32,
    pub actor: u8,
    pub mode: u32,
    pub parent_id: u16,
    pub cmd_id: u16,
    pub target_actor: u8,
    pub stage: FlightStage,
    pub ticks: u32,
}

#[derive(Debug, Default)]
struct Controller {
    turn_seq: u32,
    submitted_seq: u32,
    window_open: bool,
    window_actor: u8,
    pending: Option<PendingAction>,
}

impl Controller {
    fn on_boundary(&mut self, in_battle: bool, auto_battle: bool, open: bool, actor: u8) {
        if !in_battle {
            self.window_open = false;
            self.window_actor = NO_ACTOR;
            self.pending = None;
            return;
        }
        if !auto_battle {
            // Instant handover: F4 turned off mid-battle clears any in-flight mod submission.
            self.pending = None;
        }
        if open && actor < FIRST_MONSTER as u8 {
            if !self.window_open || self.window_actor != actor {
                self.window_open = true;
                self.window_actor = actor;
                self.turn_seq = self.turn_seq.wrapping_add(1).max(1);
                self.pending = None;
            }
        } else {
            self.window_open = false;
            self.window_actor = NO_ACTOR;
            self.pending = None;
        }
    }

    fn turn_ready(&self, in_battle: bool) -> bool {
        in_battle
            && self.window_open
            && self.window_actor < FIRST_MONSTER as u8
            && self.turn_seq > 0
            && self.submitted_seq != self.turn_seq
            && self.pending.is_none()
    }

    fn submit(
        &mut self,
        turn_seq: u32,
        actor: u8,
        mode: u32,
        parent_id: u16,
        cmd_id: u16,
        target_actor: u8,
    ) -> bool {
        if !self.window_open
            || turn_seq == 0
            || turn_seq != self.turn_seq
            || self.submitted_seq == turn_seq
            || self.pending.is_some()
        {
            return false;
        }
        if actor != NO_ACTOR && actor != self.window_actor {
            return false;
        }
        if mode > MODE_SWAP {
            return false;
        }
        if mode == MODE_SWAP && target_actor >= 8 {
            return false;
        }
        self.submitted_seq = turn_seq;
        self.pending = Some(PendingAction {
            turn_seq,
            actor: self.window_actor,
            mode,
            parent_id,
            cmd_id,
            target_actor,
            stage: FlightStage::NeedMain,
            ticks: 0,
        });
        true
    }
}

static OVERRIDE_ACTIVE: AtomicBool = AtomicBool::new(false);
static CTRL: OnceLock<Mutex<Controller>> = OnceLock::new();
static LATEST: OnceLock<Mutex<State>> = OnceLock::new();

fn ctrl() -> &'static Mutex<Controller> {
    CTRL.get_or_init(|| Mutex::new(Controller::default()))
}

fn latest() -> &'static Mutex<State> {
    LATEST.get_or_init(|| Mutex::new(State::default()))
}

/// Enable or disable Smarter Autobattle takeover while F4 auto-battle is on.
pub fn set_override(on: bool) {
    OVERRIDE_ACTIVE.store(on, Ordering::SeqCst);
    if !on
        && let Ok(mut c) = ctrl().lock()
    {
        c.pending = None;
    }
}

pub fn override_active() -> bool {
    OVERRIDE_ACTIVE.load(Ordering::Relaxed)
}

/// Submit one decision for `turn_seq`. Returns `true` if accepted.
pub fn submit(
    turn_seq: u32,
    actor: u8,
    mode: u32,
    parent_id: u16,
    cmd_id: u16,
    target_actor: u8,
) -> bool {
    if !override_active() {
        return false;
    }
    let mut c = ctrl().lock().unwrap_or_else(PoisonError::into_inner);
    let ok = c.submit(turn_seq, actor, mode, parent_id, cmd_id, target_actor);
    if ok {
        let mut st = latest().lock().unwrap_or_else(PoisonError::into_inner);
        st.turn_ready = false;
        st.in_flight = true;
    }
    ok
}

pub fn state() -> State {
    latest().lock().unwrap_or_else(PoisonError::into_inner).clone()
}

pub fn reset() {
    OVERRIDE_ACTIVE.store(false, Ordering::SeqCst);
    *ctrl().lock().unwrap_or_else(PoisonError::into_inner) = Controller::default();
    *latest().lock().unwrap_or_else(PoisonError::into_inner) = State::default();
}

/// Register the battle-pad hooks on `table` (must run before `boot_opts`).
pub fn register(table: &mut Table) {
    for (addr, f, name) in [
        (HOOK_MAIN_PAD, hook_main_pad as fn(&mut Exec, &Args, Next) -> Ret, "TOBtlGetMainPad"),
        (HOOK_STD_PAD, hook_std_pad, "TOBtlGetStdPad"),
        (HOOK_TARGET_PAD, hook_target_pad, "TOBtlGetTargetPad"),
        (HOOK_PREPARE_PAD, hook_prepare_pad, "TOGetPadStatusPrepare"),
        (HOOK_CHANGE_PAD, hook_change_pad, "TOBtlGetChangePad"),
        (HOOK_LEFT_PAD, hook_left_pad, "TOBtlGetLeftPad"),
        (HOOK_RIGHT_PAD, hook_right_pad, "TOBtlGetRightPad"),
        (HOOK_GIL_PAD, hook_gil_pad, "TOWaitBtlWinInputGil"),
    ] {
        assert!(
            table.chain(addr, Link::Rust(f)),
            "autobattle: {name} ({addr:#010x}) not in table"
        );
    }
}

/// Attach the frame-boundary observer to `shared`.
pub fn observe(shared: &Arc<Shared>) {
    reset();
    let weak: Weak<Shared> = Arc::downgrade(shared);
    shared.observers.add(Arc::new(move |snap| {
        let Some(shared) = weak.upgrade() else {
            return;
        };
        let arena = Arc::clone(shared.arena());
        let next = read_state(&arena, snap.update);
        *latest().lock().unwrap_or_else(PoisonError::into_inner) = next;
    }));
}

// ---- Live hook execution over Arena + Exec --------------------------------------------------

struct ArenaMem<'a>(&'a Arena);

impl Mem for ArenaMem<'_> {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) {
        if self.0.is_mapped(addr, out.len()) {
            self.0.read_bytes(addr, out);
        } else {
            out.fill(0);
        }
    }

    fn write_bytes(&mut self, addr: u32, data: &[u8]) {
        if self.0.is_mapped(addr, data.len()) {
            self.0.write_bytes(addr, data);
        }
    }

    fn image_base(&self) -> u32 {
        ffx_bridge::IMAGE_BASE
    }
}

fn should_intercept(exec: &Exec) -> bool {
    if !OVERRIDE_ACTIVE.load(Ordering::Relaxed) {
        return false;
    }
    let arena = exec.arena();
    if !arena.is_mapped(AUTO_BATTLE, 4) {
        return false;
    }
    let mut b = [0u8; 4];
    arena.read_bytes(AUTO_BATTLE, &mut b);
    let auto_on = u32::from_le_bytes(b) == 1;
    if !auto_on
        && let Ok(mut c) = ctrl().lock()
    {
        c.pending = None;
    }
    auto_on
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum PadOutcome {
    /// Pass directly to the game's original handler (`next.call`).
    PassThrough,
    /// Handled or held by Smarter Autobattle (skip `next.call`).
    Intercepted,
}

fn call_exec(exec: &mut Exec, addr: u32, args: &[u32]) -> u32 {
    exec.call_cdecl(addr, args).unwrap_or(0)
}

fn hook_main_pad(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if !should_intercept(exec) {
        return next.call(exec, args);
    }
    let w = args.stack.first().copied().unwrap_or(0);
    let mut action = ctrl().lock().unwrap_or_else(PoisonError::into_inner).pending;
    let outcome = {
        let arena = exec.arena().clone();
        let mut mem = ArenaMem(&arena);
        step_main_pad(&mut mem, w, &mut action, |_, addr, a| call_exec(exec, addr, a))
    };
    ctrl().lock().unwrap_or_else(PoisonError::into_inner).pending = action;
    match outcome {
        PadOutcome::PassThrough => next.call(exec, args),
        PadOutcome::Intercepted => Ret::eax(0),
    }
}

fn hook_std_pad(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if !should_intercept(exec) {
        return next.call(exec, args);
    }
    let w = args.stack.first().copied().unwrap_or(0);
    let mut action = ctrl().lock().unwrap_or_else(PoisonError::into_inner).pending;
    let outcome = {
        let arena = exec.arena().clone();
        let mut mem = ArenaMem(&arena);
        step_sub_pad(&mut mem, w, false, &mut action, |_, addr, a| call_exec(exec, addr, a))
    };
    ctrl().lock().unwrap_or_else(PoisonError::into_inner).pending = action;
    match outcome {
        PadOutcome::PassThrough => next.call(exec, args),
        PadOutcome::Intercepted => Ret::eax(0),
    }
}

fn hook_left_pad(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if !should_intercept(exec) {
        return next.call(exec, args);
    }
    let w = args.stack.first().copied().unwrap_or(0);
    let mut action = ctrl().lock().unwrap_or_else(PoisonError::into_inner).pending;
    let outcome = {
        let arena = exec.arena().clone();
        let mut mem = ArenaMem(&arena);
        step_sub_pad(&mut mem, w, true, &mut action, |_, addr, a| call_exec(exec, addr, a))
    };
    ctrl().lock().unwrap_or_else(PoisonError::into_inner).pending = action;
    match outcome {
        PadOutcome::PassThrough => next.call(exec, args),
        PadOutcome::Intercepted => Ret::eax(0),
    }
}

fn hook_target_pad(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if !should_intercept(exec) {
        return next.call(exec, args);
    }
    let w = args.stack.first().copied().unwrap_or(0);
    let mut action = ctrl().lock().unwrap_or_else(PoisonError::into_inner).pending;
    let outcome = {
        let arena = exec.arena().clone();
        let mut mem = ArenaMem(&arena);
        step_target_pad(&mut mem, w, &mut action, |_, addr, a| call_exec(exec, addr, a))
    };
    ctrl().lock().unwrap_or_else(PoisonError::into_inner).pending = action;
    match outcome {
        PadOutcome::PassThrough => next.call(exec, args),
        PadOutcome::Intercepted => Ret::eax(0),
    }
}

fn hook_change_pad(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    if !should_intercept(exec) {
        return next.call(exec, args);
    }
    let w = args.stack.first().copied().unwrap_or(0);
    let mut action = ctrl().lock().unwrap_or_else(PoisonError::into_inner).pending;
    let outcome = {
        let arena = exec.arena().clone();
        let mut mem = ArenaMem(&arena);
        step_change_pad(&mut mem, w, &mut action, |_, addr, a| call_exec(exec, addr, a))
    };
    ctrl().lock().unwrap_or_else(PoisonError::into_inner).pending = action;
    match outcome {
        PadOutcome::PassThrough => next.call(exec, args),
        PadOutcome::Intercepted => Ret::eax(0),
    }
}

fn hook_cancel_to_main(exec: &mut Exec, args: &Args, next: Next, ret_one: bool) -> Ret {
    if !should_intercept(exec) {
        return next.call(exec, args);
    }
    let w = args.stack.first().copied().unwrap_or(0);
    let mut action = ctrl().lock().unwrap_or_else(PoisonError::into_inner).pending;
    let outcome = {
        let arena = exec.arena().clone();
        let mut mem = ArenaMem(&arena);
        step_unwind_pad(&mut mem, w, &mut action, |_, addr, a| call_exec(exec, addr, a))
    };
    ctrl().lock().unwrap_or_else(PoisonError::into_inner).pending = action;
    match outcome {
        PadOutcome::PassThrough => next.call(exec, args),
        PadOutcome::Intercepted => Ret::eax(u32::from(ret_one)),
    }
}

fn hook_prepare_pad(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    hook_cancel_to_main(exec, args, next, false)
}

fn hook_right_pad(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    hook_cancel_to_main(exec, args, next, false)
}

fn hook_gil_pad(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    hook_cancel_to_main(exec, args, next, true)
}

// ---- Pure Mem-generic step functions (unit-tested directly against ffx-rust) ----------------

fn window_idle<M: Mem>(mem: &M, w: u32) -> bool {
    mem.read::<u32>(mem.rebase(BTL_WINDOW_OPEN)) != 0
        && mem.read::<u32>(w.wrapping_add(0x88)) == mem.rebase(SCROLL_DONE)
}

fn commit_window_command<M: Mem>(
    mem: &mut M,
    w: u32,
    actor: u32,
    cmd_id: u16,
    call: &mut impl FnMut(&mut M, u32, &[u32]) -> u32,
) -> bool {
    let list_ptr: u32 = mem.read(w.wrapping_add(0x20));
    let count: i16 = mem.read(w.wrapping_add(0x44));
    if list_ptr != 0 && count > 0 {
        for i in 0..count.min(200) {
            let entry: u16 = mem.read(list_ptr.wrapping_add((i32::from(i) * 2).cast_unsigned()));
            if entry == cmd_id {
                mem.write(w.wrapping_add(0x42), i);
                mem.write(w.wrapping_add(0x0e), i);
                break;
            }
        }
    }
    mem.write(w.wrapping_add(0x16), cmd_id);
    mem.write(w.wrapping_add(0x1e), cmd_id);
    let picks_needed: i8 = mem.read(w.wrapping_add(0x0a));
    if picks_needed <= 1 {
        mem.write(w.wrapping_add(0x0b), 1i8);
    }
    call(mem, FN_SET_NEXT_ACTION, &[actor, u32::from(cmd_id)]) == 1
}

fn execute_defend<M: Mem>(
    mem: &mut M,
    actor: u32,
    call: &mut impl FnMut(&mut M, u32, &[u32]) -> u32,
) -> bool {
    #[allow(clippy::cast_possible_truncation)]
    let skip = call(mem, FN_GET_SKIP_CMD, &[actor]) as u16;
    if skip == 0 {
        return false;
    }
    let rec = mem.rebase(BTL_COMMAND_REC);
    let who = (actor & 0xff) as u8;
    mem.write(rec, who);
    mem.write(rec.wrapping_add(3), 1u8);
    mem.write(rec.wrapping_add(8), skip);
    mem.write(rec.wrapping_add(0x0a), 0xffu16);
    let bit = 1u32.wrapping_shl(u32::from(who));
    mem.write(rec.wrapping_add(0x10), bit);
    mem.write(mem.rebase(TARGET_SEL_MASK), bit);
    call(mem, FN_SET_BTL_COMMAND, &[rec, 0, 0]);
    let chr_at = mem.rebase(BTL_WINDOW_CHR);
    let current = i32::from(mem.read::<i16>(chr_at)).cast_unsigned();
    call(mem, FN_CLOSE_BTL_WINDOW, &[current]);
    mem.write(mem.rebase(BTL_HELP_WIN), 0u8);
    call(mem, FN_SEQ_INIT_ALL_SCENE, &[2]);
    mem.write(chr_at, 0xffu16);
    true
}

/// Runs the exact fallback decision on `TOBtlGetMainPad` (mirrors `ffx_system::tolib::bridge::to_btl_get_main_pad`
/// with `LIBRA_AUTO == 1`).
#[cfg(test)]
pub fn execute_fallback_main<M: Mem>(
    mem: &mut M,
    w: u32,
    call: &mut impl FnMut(&mut M, u32, &[u32]) -> u32,
) {
    if !window_idle(mem, w) {
        return;
    }
    let actor = i32::from(mem.read::<i16>(w.wrapping_add(8))).cast_unsigned();
    if mem.read::<u32>(mem.rebase(COMMAND_MISSED)) == 1 && execute_defend(mem, actor, call) {
        return;
    }
    mem.write(mem.rebase(AUTO_FLAG), 0u32);
    if mem.read::<i16>(w.wrapping_add(0x42)) > 0 {
        mem.write(w.wrapping_add(0x42), 0i16);
    }
    let chr = i32::from(mem.read::<i16>(mem.rebase(BTL_WINDOW_CHR))).cast_unsigned();
    if call(mem, FN_CHECK_CMD_USE, &[chr, 0x3000]).cast_signed() < 0 {
        call(mem, FN_FORCE_AUTO_OFF, &[]);
    }
    let list_ptr: u32 = mem.read(w.wrapping_add(0x20));
    let cmd0: u16 = if list_ptr != 0 { mem.read(list_ptr) } else { 0x3000 };
    if call(mem, FN_CHECK_CMD_USE, &[actor, u32::from(cmd0)]).cast_signed() >= 0 {
        commit_window_command(mem, w, actor, cmd0, call);
    }
}

/// Step `TOBtlGetMainPad(w)` under Smarter Autobattle override.
pub fn step_main_pad<M: Mem>(
    mem: &mut M,
    w: u32,
    pending: &mut Option<PendingAction>,
    mut call: impl FnMut(&mut M, u32, &[u32]) -> u32,
) -> PadOutcome {
    if !window_idle(mem, w) {
        return PadOutcome::Intercepted;
    }
    let Some(act) = pending.as_mut() else {
        return PadOutcome::Intercepted;
    };
    act.ticks = act.ticks.saturating_add(1);
    if act.ticks > MAX_FLIGHT_TICKS {
        act.mode = MODE_FALLBACK;
        act.stage = FlightStage::NeedMain;
    }
    if act.stage == FlightStage::Done {
        return PadOutcome::Intercepted;
    }
    let actor = i32::from(mem.read::<i16>(w.wrapping_add(8))).cast_unsigned();
    match act.mode {
        MODE_FALLBACK => {
            act.stage = FlightStage::NeedTarget;
            PadOutcome::PassThrough
        }
        MODE_DEFEND => {
            if execute_defend(mem, actor, &mut call) {
                act.stage = FlightStage::Done;
                PadOutcome::Intercepted
            } else {
                act.mode = MODE_FALLBACK;
                act.stage = FlightStage::NeedTarget;
                PadOutcome::PassThrough
            }
        }
        MODE_SWAP => {
            let summoned = call(mem, FN_GET_SAVE_CHR_SUMMON, &[actor]) != 0;
            if !summoned && call(mem, FN_SET_NEXT_ACTION, &[actor, CMD_CHANGE]) == 1 {
                act.stage = FlightStage::NeedSwap;
                PadOutcome::Intercepted
            } else {
                act.mode = MODE_FALLBACK;
                act.stage = FlightStage::NeedTarget;
                PadOutcome::PassThrough
            }
        }
        MODE_COMMAND => {
            if act.parent_id == 0 {
                if call(mem, FN_CHECK_CMD_USE, &[actor, u32::from(act.cmd_id)]).cast_signed() < 0 {
                    act.mode = MODE_FALLBACK;
                    act.stage = FlightStage::NeedTarget;
                    return PadOutcome::PassThrough;
                }
                if commit_window_command(mem, w, actor, act.cmd_id, &mut call) {
                    act.stage = if mem.read::<u32>(mem.rebase(BTL_WINDOW_OPEN)) == 0 {
                        FlightStage::Done
                    } else {
                        FlightStage::NeedTarget
                    };
                } else {
                    act.mode = MODE_FALLBACK;
                    act.stage = FlightStage::NeedTarget;
                    return PadOutcome::PassThrough;
                }
            } else {
                let ok = if act.parent_id == 0xffff {
                    call(mem, FN_SET_NEXT_ACTION, &[actor, 0xffff]) == 1
                } else {
                    if call(mem, FN_CHECK_CMD_USE, &[actor, u32::from(act.parent_id)]).cast_signed() < 0 {
                        act.mode = MODE_FALLBACK;
                        act.stage = FlightStage::NeedTarget;
                        return PadOutcome::PassThrough;
                    }
                    commit_window_command(mem, w, actor, act.parent_id, &mut call)
                };
                if ok {
                    act.stage = FlightStage::NeedSub;
                } else {
                    act.mode = MODE_FALLBACK;
                    act.stage = FlightStage::NeedTarget;
                    return PadOutcome::PassThrough;
                }
            }
            PadOutcome::Intercepted
        }
        _ => {
            act.mode = MODE_FALLBACK;
            act.stage = FlightStage::NeedTarget;
            PadOutcome::PassThrough
        }
    }
}

/// Step `TOBtlGetStdPad(w)` / `TOBtlGetLeftPad(w)` under Smarter Autobattle override.
pub fn step_sub_pad<M: Mem>(
    mem: &mut M,
    w: u32,
    is_left: bool,
    pending: &mut Option<PendingAction>,
    mut call: impl FnMut(&mut M, u32, &[u32]) -> u32,
) -> PadOutcome {
    if !is_left && !window_idle(mem, w) {
        return PadOutcome::Intercepted;
    }
    let Some(act) = pending.as_mut() else {
        return PadOutcome::Intercepted;
    };
    act.ticks = act.ticks.saturating_add(1);
    if act.mode == MODE_FALLBACK || act.ticks > MAX_FLIGHT_TICKS {
        act.mode = MODE_FALLBACK;
        return PadOutcome::PassThrough;
    }
    if act.stage == FlightStage::NeedMain {
        if mem.read::<i8>(mem.rebase(BTL_ACTION_DEPTH)) > 0 {
            call(mem, FN_SET_PREV_ACTION, &[]);
            let n = mem.read::<u8>(w.wrapping_add(1)).wrapping_add(1);
            mem.write(w.wrapping_add(1), n);
        }
        return PadOutcome::Intercepted;
    }
    if act.stage != FlightStage::NeedSub {
        return PadOutcome::Intercepted;
    }
    let actor = i32::from(mem.read::<i16>(w.wrapping_add(8))).cast_unsigned();
    if call(mem, FN_CHECK_CMD_USE, &[actor, u32::from(act.cmd_id)]).cast_signed() < 0
        || !commit_window_command(mem, w, actor, act.cmd_id, &mut call)
    {
        if mem.read::<i8>(mem.rebase(BTL_ACTION_DEPTH)) > 0 {
            call(mem, FN_SET_PREV_ACTION, &[]);
            let n = mem.read::<u8>(w.wrapping_add(1)).wrapping_add(1);
            mem.write(w.wrapping_add(1), n);
        }
        act.mode = MODE_FALLBACK;
        act.stage = FlightStage::NeedMain;
        return PadOutcome::Intercepted;
    }
    act.stage = if mem.read::<u32>(mem.rebase(BTL_WINDOW_OPEN)) == 0 {
        FlightStage::Done
    } else {
        FlightStage::NeedTarget
    };
    PadOutcome::Intercepted
}

/// Step `TOBtlGetChangePad(w)` (`0x008a_2160`): selects `act.target_actor` from the reserve
/// party list (matching `tolib::bridge::btl_get_change_pad`), or unwinds back to main.
pub fn step_change_pad<M: Mem>(
    mem: &mut M,
    w: u32,
    pending: &mut Option<PendingAction>,
    mut call: impl FnMut(&mut M, u32, &[u32]) -> u32,
) -> PadOutcome {
    let Some(act) = pending.as_mut() else {
        return PadOutcome::Intercepted;
    };
    act.ticks = act.ticks.saturating_add(1);
    if act.mode == MODE_FALLBACK || act.ticks > MAX_FLIGHT_TICKS {
        act.mode = MODE_FALLBACK;
        return PadOutcome::PassThrough;
    }
    if act.mode != MODE_SWAP || act.stage != FlightStage::NeedSwap {
        if mem.read::<i8>(mem.rebase(BTL_ACTION_DEPTH)) > 0 {
            call(mem, FN_SET_PREV_ACTION, &[]);
            let n = mem.read::<u8>(w.wrapping_add(1)).wrapping_add(1);
            mem.write(w.wrapping_add(1), n);
        }
        return PadOutcome::Intercepted;
    }
    let actor = i32::from(mem.read::<i16>(w.wrapping_add(8))).cast_unsigned();
    let want = u16::from(act.target_actor);
    let list_ptr: u32 = mem.read(w.wrapping_add(0x20));
    let count = mem.read::<i32>(mem.rebase(CHANGE_COUNT)).clamp(0, 16);
    let mut found_row: Option<i16> = None;
    if list_ptr != 0 {
        for r in 0..count {
            let entry: u16 = mem.read(list_ptr.wrapping_add((r * 2).cast_unsigned()));
            if entry == want {
                #[allow(clippy::cast_possible_truncation)]
                {
                    found_row = Some(r as i16);
                }
                break;
            }
        }
    }
    if let Some(row) = found_row {
        mem.write(w.wrapping_add(0x42), row);
        mem.write(w.wrapping_add(0x0e), row);
        mem.write(w.wrapping_add(0x16), want);
        if call(mem, FN_CHECK_CMD_USE, &[actor, u32::from(want)]).cast_signed() >= 0 {
            let n = mem.read::<u8>(w.wrapping_add(1)).wrapping_add(1);
            mem.write(w.wrapping_add(1), n);
            if call(mem, FN_SET_NEXT_ACTION, &[actor, u32::from(want)]) == 1 {
                act.stage = FlightStage::Done;
                return PadOutcome::Intercepted;
            }
        }
    }
    // Requested member unavailable/refused: unwind to main and fall back cleanly.
    if mem.read::<i8>(mem.rebase(BTL_ACTION_DEPTH)) > 0 {
        call(mem, FN_SET_PREV_ACTION, &[]);
        let n = mem.read::<u8>(w.wrapping_add(1)).wrapping_add(1);
        mem.write(w.wrapping_add(1), n);
    }
    act.mode = MODE_FALLBACK;
    act.stage = FlightStage::NeedMain;
    PadOutcome::Intercepted
}

/// Find `(side, index, bits)` matching `target_actor` in the game's live target lists.
pub fn find_target_slot<M: Mem>(mem: &M, target_actor: u8) -> Option<(u16, u16, u32)> {
    if target_actor >= 28 {
        return None;
    }
    let bit = 1u32 << u32::from(target_actor);
    let cur_side = mem.read::<u16>(mem.rebase(TARGET_SIDE));
    let switchable = mem.read::<u16>(mem.rebase(TARGET_SWITCHABLE)) == 1;

    let search_side = |side: u16| -> Option<(u16, u16, u32)> {
        let (count_addr, list_addr, cap) = if side == 0 {
            (TARGET_PARTY_COUNT, TARGET_PARTY_LIST, 20usize)
        } else {
            (TARGET_MONSTER_COUNT, TARGET_MONSTER_LIST, 8usize)
        };
        let count = usize::from(mem.read::<u16>(mem.rebase(count_addr))).min(cap);
        let list_base = mem.rebase(list_addr);
        let mut fallback = None;
        for idx in 0..count {
            #[allow(clippy::cast_possible_truncation)]
            let bits = mem.read::<u32>(list_base.wrapping_add((idx * 4) as u32));
            if bits == bit {
                #[allow(clippy::cast_possible_truncation)]
                return Some((side, idx as u16, bits));
            }
            if fallback.is_none() && (bits & bit) != 0 {
                #[allow(clippy::cast_possible_truncation)]
                {
                    fallback = Some((side, idx as u16, bits));
                }
            }
        }
        fallback
    };

    if let Some(found) = search_side(cur_side) {
        return Some(found);
    }
    if switchable {
        let other = if cur_side == 0 { 1 } else { 0 };
        return search_side(other);
    }
    None
}

/// Step `TOBtlGetTargetPad(w)` under Smarter Autobattle override.
pub fn step_target_pad<M: Mem>(
    mem: &mut M,
    w: u32,
    pending: &mut Option<PendingAction>,
    mut call: impl FnMut(&mut M, u32, &[u32]) -> u32,
) -> PadOutcome {
    let Some(act) = pending.as_mut() else {
        return PadOutcome::Intercepted;
    };
    act.ticks = act.ticks.saturating_add(1);
    if act.mode == MODE_FALLBACK || act.ticks > MAX_FLIGHT_TICKS {
        act.stage = FlightStage::Done;
        return PadOutcome::PassThrough;
    }
    let actor = i32::from(mem.read::<i16>(w.wrapping_add(8))).cast_unsigned();
    if act.stage == FlightStage::NeedMain {
        call(mem, FN_RESET_BTL_TARGET, &[actor]);
        call(mem, FN_SET_PREV_ACTION, &[]);
        return PadOutcome::Intercepted;
    }
    if act.stage == FlightStage::Done {
        return PadOutcome::Intercepted;
    }

    if act.target_actor != TARGET_DEFAULT
        && let Some((side, index, bits)) = find_target_slot(mem, act.target_actor)
    {
        let (count_addr, list_addr) = if side == 0 {
            (TARGET_PARTY_COUNT, TARGET_PARTY_LIST)
        } else {
            (TARGET_MONSTER_COUNT, TARGET_MONSTER_LIST)
        };
        let count = mem.read::<u16>(mem.rebase(count_addr));
        mem.write(mem.rebase(TARGET_SIDE), side);
        mem.write(mem.rebase(TARGET_INDEX), index);
        mem.write(mem.rebase(TARGET_COUNT), count);
        mem.write(mem.rebase(TARGET_LIST_PTR), mem.rebase(list_addr));
        mem.write(mem.rebase(TARGET_SEL_MASK), bits);
        let mode = mem.read::<u32>(mem.rebase(TARGET_MODE));
        let target_chr: u16 = if mode != 0 && mode != 3 {
            0xff
        } else {
            let mut highest = 0xffu16;
            for c in 0..28u16 {
                if bits & (1u32 << c) != 0 {
                    highest = c;
                }
            }
            highest
        };
        mem.write(mem.rebase(TARGET_CHR), target_chr);
        let depth = i32::from(mem.read::<i8>(mem.rebase(BTL_ACTION_DEPTH))).wrapping_mul(0xf0);
        let win = mem.rebase(0x0133_c952).wrapping_add(depth.cast_unsigned());
        mem.write(win.wrapping_add(0x40), index);
        mem.write(win.wrapping_add(0xd6), bits);
        mem.write(win.wrapping_add(0xd2), side);
        let action_chr = u32::from(mem.read::<u16>(mem.rebase(ACTION_CHR)));
        call(mem, FN_SET_BTL_TARGET, &[action_chr, bits]);
    }

    let r = call(mem, FN_SET_NEXT_ACTION, &[actor, 0x3115]);
    if r.cast_signed() >= 0 {
        act.stage = FlightStage::Done;
    } else {
        call(mem, FN_RESET_BTL_TARGET, &[actor]);
        call(mem, FN_SET_PREV_ACTION, &[]);
        act.mode = MODE_FALLBACK;
        act.stage = FlightStage::NeedMain;
    }
    PadOutcome::Intercepted
}

/// Unwind auxiliary sub-windows (Right page, Prepare, Gil) back to main window.
pub fn step_unwind_pad<M: Mem>(
    mem: &mut M,
    w: u32,
    pending: &mut Option<PendingAction>,
    mut call: impl FnMut(&mut M, u32, &[u32]) -> u32,
) -> PadOutcome {
    let Some(act) = pending.as_mut() else {
        return PadOutcome::Intercepted;
    };
    if act.mode == MODE_FALLBACK {
        return PadOutcome::PassThrough;
    }
    if mem.read::<i8>(mem.rebase(BTL_ACTION_DEPTH)) > 0 {
        call(mem, FN_SET_PREV_ACTION, &[]);
        let n = mem.read::<u8>(w.wrapping_add(1)).wrapping_add(1);
        mem.write(w.wrapping_add(1), n);
    }
    PadOutcome::Intercepted
}

// ---- Read-only battle state & command catalog inspection (Overlay) --------------------------

fn dispatch_read<M: Mem>(mem: &mut M, at: u32, a: &[u32]) -> u32 {
    let arg = |k: usize| a.get(k).copied().unwrap_or(0);
    match at {
        0x0079_a4b0 => ffx_battle::stat::bridge::ms_get_com_data(mem, arg(0), arg(1)),
        0x0079_a5b0 => ffx_battle::turn::bridge::ms_get_command_use(mem, arg(0), arg(1)),
        0x0078_c690 => ffx_battle::command::bridge::ms_check_use_command(
            mem,
            arg(0),
            arg(1),
            arg(2).cast_signed(),
        )
        .cast_unsigned(),
        0x0089_b5a0 => ffx_system::tolib::bridge::to_get_save_window(
            mem,
            arg(0),
            arg(1),
            arg(2),
            CHECK_FRAME + 0x10,
            dispatch_read,
        ),
        0x0078_5410 => ffx_battle::menu::bridge::ms_get_save_window(mem, arg(0), arg(1), arg(2)),
        _ => 0,
    }
}

fn check_command_use(mem: &mut impl Mem, actor: u32, id: u32) -> i32 {
    ffx_system::tolib::bridge::to_check_btl_command_use(mem, actor, id, CHECK_FRAME, dispatch_read)
        .cast_signed()
}

fn read_cmd_meta(mem: &impl Mem, rec: u32) -> (u8, u8, u8) {
    if rec == 0 {
        return (0, 0, 0);
    }
    let target_flags = mem.read::<u8>(rec.wrapping_add(0x1a));
    let flags = mem.read::<u32>(rec.wrapping_add(0x1c));
    let dmg_flags = mem.read::<u16>(rec.wrapping_add(0x20));
    let formula = mem.read::<u8>(rec.wrapping_add(0x28));
    let power = mem.read::<u8>(rec.wrapping_add(0x2a));
    let mut out = 0u8;
    if mem.read::<u8>(rec.wrapping_add(0x26)) != 0 {
        out |= CMD_IS_OVERDRIVE;
    }
    if (flags & 0x200) != 0 {
        out |= CMD_IS_STEAL;
    }
    if (target_flags & 0x0c) != 0 {
        out |= CMD_IS_MULTI;
    }
    let heals = (dmg_flags & 0x10) != 0;
    if heals {
        out |= CMD_IS_HEAL;
    } else if formula != 0 && ((dmg_flags & 3) != 0 || power > 0) {
        out |= CMD_IS_DAMAGING;
    }
    (out, power, formula)
}

fn read_enemies(mem: &impl Mem) -> Vec<EnemyTrait> {
    let steal_rule = mem.read::<u8>(STEAL_RULE);
    let mut out = Vec::new();
    for i in FIRST_MONSTER..ACTORS {
        if out.len() >= MAX_ENEMIES {
            break;
        }
        let a = ms_get_chr(mem, i);
        if a == 0 {
            continue;
        }
        let b = |o: u32| mem.read::<u8>(a.wrapping_add(o));
        if b(0xdc8) == 0 {
            continue;
        }
        let id: u16 = mem.read(a.wrapping_add(0x0e));
        if id == 0xffff || b(0xdd9) == 0 || b(0xddd) != 0 {
            continue;
        }
        let flying = b(0x505) != 0;
        let resist: u16 = mem.read(a.wrapping_add(0x5b8));
        let armored = (resist & 1) != 0;
        let is_chest = id == MONSTER_TREASURE_CHEST;
        let evasion = b(0x5ae);
        let steal_count = b(0xdeb);
        let spoils: u32 = mem.read(a.wrapping_add(0xf88));
        let (steal_chance, steal_common, stealable) = if is_chest {
            // Omega Ruins Treasure Chest (m211): its script resolves Steal/Mug directly
            // (opening for loot or revealing a Mimic), so it is stealable while alive & un-stolen.
            let alive = b(0xdcc) == 0 && steal_count == 0;
            (if alive { 255 } else { 0 }, 0, alive)
        } else if spoils != 0 && steal_rule != 2 {
            let chance = mem.read::<u8>(spoils.wrapping_add(0x0a));
            let common_item: u16 = mem.read(spoils.wrapping_add(0x24));
            let common_count = mem.read::<u8>(spoils.wrapping_add(0x28));
            let ok = chance != 0 && common_count != 0 && (common_item & 0xf000) == 0x2000;
            (if ok { chance } else { 0 }, if ok { common_item } else { 0 }, ok)
        } else {
            (0, 0, false)
        };
        let mut traits = 0u8;
        if flying {
            traits |= TRAIT_FLYING;
        }
        if armored {
            traits |= TRAIT_ARMORED;
        }
        if stealable {
            traits |= TRAIT_STEALABLE;
        }
        if is_chest {
            traits |= TRAIT_CHEST;
        }
        out.push(EnemyTrait {
            index: i.to_le_bytes()[0],
            traits,
            monster_id: id,
            evasion,
            steal_count,
            steal_chance,
            elem_absorb: b(0x5da),
            elem_immune: b(0x5db),
            elem_half: b(0x5dc),
            elem_weak: b(0x5dd),
            steal_common,
        });
    }
    out
}

/// Checks whether character `chr` (`0..8`) knows any command with the game's Steal bit (`+0x1c & 0x200`).
/// Returns `(has_steal, has_mug)` (Mug also deals damage; pure Steal does not).
fn character_steal_caps(mem: &mut impl Mem, chr: u32) -> (bool, bool) {
    let mut has_steal = false;
    let mut has_mug = false;
    // Standard player abilities live in 0x3010..=0x3067 (Skills, Specials, Magics).
    for id in 0x3010u32..=0x3067 {
        if ffx_battle::save::bridge::ms_get_save_command(mem, chr.cast_signed(), id) == 0 {
            continue;
        }
        let rec = ffx_battle::stat::bridge::ms_get_com_data(mem, id, 0);
        if rec == 0 {
            continue;
        }
        let (meta, _, _) = read_cmd_meta(mem, rec);
        if (meta & CMD_IS_STEAL) != 0 {
            has_steal = true;
            if (meta & CMD_IS_DAMAGING) != 0 {
                has_mug = true;
            }
        }
    }
    (has_steal, has_mug)
}

fn read_reserve<S: Source>(source: &S, choosing_actor: u32) -> (bool, Vec<ReserveEntry>) {
    let mut mem = Overlay::new(source);
    let swap_ok = if choosing_actor < FIRST_MONSTER {
        ffx_battle::save::bridge::ms_get_save_chr_summon(&mut mem, choosing_actor) == 0
            && ffx_battle::stat::bridge::ms_get_com_data(&mut mem, CMD_CHANGE, 0) != 0
            && check_command_use(&mut mem, choosing_actor, CMD_CHANGE) >= 0
    } else {
        false
    };

    let extra = ffx_battle::ability::bridge::PARTY_EXTRA.get(&mem);
    let mut order = Vec::with_capacity(MAX_RESERVE);
    let mut seen = 0u16;
    for &c in extra.iter().take(MAX_RESERVE) {
        let i = u32::from(c);
        if i < 8 && (seen & (1 << i)) == 0 {
            seen |= 1 << i;
            order.push(i);
        }
    }
    for i in 0..8u32 {
        if (seen & (1 << i)) == 0 {
            order.push(i);
        }
    }

    let mut out = Vec::new();
    for i in order {
        let a = ms_get_chr(&mem, i);
        if a == 0 {
            continue;
        }
        let b = |m: &Overlay<'_, S>, o: u32| m.read::<u8>(a.wrapping_add(o));
        if b(&mem, 0x10) == 0 || b(&mem, 0xdc8) != 0 || b(&mem, 0xdcd) != 0 {
            continue;
        }
        let dead = b(&mem, 0xdcc) != 0;
        let stone = (b(&mem, 0x606) & 4) != 0;
        let sleep = b(&mem, 0x608) != 0;
        let confuse = (b(&mem, 0x606) & 0x100u16.to_le_bytes()[0]) != 0
            || (mem.read::<u16>(a.wrapping_add(0x606)) & 0x300) != 0;
        let can_act = !dead && !stone && !sleep && !confuse;
        let hp = ffx_battle::actor::bridge::ms_get_ram_chr_hp(&mem, i).cast_signed().max(0);
        let max_hp = ffx_battle::actor::bridge::ms_get_ram_chr_hp_max(&mem, i).cast_signed().max(1);
        #[allow(clippy::cast_possible_truncation)]
        let hp_pct = ((i64::from(hp) * 100) / i64::from(max_hp)).clamp(0, 100) as u8;
        let (has_steal, has_mug) = character_steal_caps(&mut mem, i);
        let mut flags = 0u8;
        if dead {
            flags |= RES_DEAD;
        }
        if stone {
            flags |= RES_STONE;
        }
        if can_act {
            flags |= RES_CAN_ACT;
        }
        if has_steal {
            flags |= RES_CAN_STEAL;
        }
        if has_mug {
            flags |= RES_CAN_MUG;
        }
        out.push(ReserveEntry {
            index: i.to_le_bytes()[0],
            flags,
            hp_pct,
        });
    }
    (swap_ok, out)
}

fn read_actor_commands<S: Source>(source: &S, actor: u32) -> Vec<CommandEntry> {
    if actor >= FIRST_MONSTER {
        return Vec::new();
    }
    let mut mem = Overlay::new(source);
    let mut out = Vec::new();
    let count_at = CHECK_FRAME + 0x40;

    // 1. Main menu entries (`MsGetSaveWindow(actor, 0, &n)`).
    mem.write(count_at, 0u32);
    let main_list = ffx_battle::menu::bridge::ms_get_save_window(&mut mem, actor, 0, count_at);
    let main_n = mem.read::<u32>(count_at).min(16);
    let mut submenus: Vec<(u16, u8)> = Vec::new();
    for k in 0..main_n {
        if out.len() >= MAX_COMMANDS {
            break;
        }
        let id: u16 = mem.read(main_list.wrapping_add(2 * k));
        if id == 0xff || id == 0 {
            continue;
        }
        let use_res = check_command_use(&mut mem, actor, u32::from(id));
        if use_res == -4 {
            continue;
        }
        let usable = use_res >= 0;
        let rec = ffx_battle::stat::bridge::ms_get_com_data(&mut mem, u32::from(id), 0);
        let sub_kind = if rec != 0 { mem.read::<u8>(rec.wrapping_add(0x17)) } else { 0 };
        if sub_kind != 0 && sub_kind <= 0x80 && use_res > 0 && use_res <= 0x80 {
            submenus.push((id, sub_kind));
        } else {
            let mp = if rec != 0 {
                u16::try_from(
                    ffx_battle::command::bridge::ms_get_command_mp(&mut mem, actor, rec).max(0),
                )
                .unwrap_or(u16::MAX)
            } else {
                0
            };
            let (meta, power, formula) = read_cmd_meta(&mem, rec);
            let flags = (u8::from(usable) * CMD_USABLE) | meta;
            out.push(CommandEntry {
                id,
                parent_id: 0,
                window_kind: KIND_MAIN,
                flags,
                mp_cost: mp,
                item_count: 0,
                power,
                formula,
            });
        }
    }

    // 2. Submenus opened from the main menu.
    for (parent_id, sub_kind) in submenus {
        let mut sub_mem = Overlay::new(source);
        sub_mem.write(count_at, 0u32);
        let list = ffx_battle::menu::bridge::ms_get_save_window(
            &mut sub_mem,
            actor,
            u32::from(sub_kind),
            count_at,
        );
        let n = sub_mem.read::<u32>(count_at).min(128);
        for k in 0..n {
            if out.len() >= MAX_COMMANDS {
                break;
            }
            let id: u16 = sub_mem.read(list.wrapping_add(2 * k));
            if id == 0xff || id == 0 {
                continue;
            }
            let is_item = (id & 0xf000) == 0x2000;
            let is_cmd = (id & 0xf000) == 0x3000;
            if !is_item && !is_cmd {
                continue;
            }
            let use_res = check_command_use(&mut sub_mem, actor, u32::from(id));
            if use_res == -4 {
                continue;
            }
            let usable = use_res >= 0;
            let rec = ffx_battle::stat::bridge::ms_get_com_data(&mut sub_mem, u32::from(id), 0);
            let (meta, power, formula) = read_cmd_meta(&sub_mem, rec);
            let mut flags = (u8::from(usable) * CMD_USABLE) | meta;
            let (mp_cost, item_count) = if is_item {
                flags |= CMD_IS_ITEM;
                let qty = u16::try_from(
                    ffx_battle::save::bridge::ms_get_save_item_num(&mut sub_mem, u32::from(id)),
                )
                .unwrap_or(0);
                (0, qty)
            } else {
                let mp = if rec != 0 {
                    u16::try_from(
                        ffx_battle::command::bridge::ms_get_command_mp(&mut sub_mem, actor, rec)
                            .max(0),
                    )
                    .unwrap_or(u16::MAX)
                } else {
                    0
                };
                (mp, 0)
            };
            out.push(CommandEntry {
                id,
                parent_id,
                window_kind: sub_kind,
                flags,
                mp_cost,
                item_count,
                power,
                formula,
            });
        }
    }

    // 3. Left page (Overdrive / Trigger Commands) when available.
    {
        let mut left_mem = Overlay::new(source);
        if ffx_battle::minor::bridge::ms_check_left_window(&mut left_mem, actor) > 0 {
            left_mem.write(count_at, 0u32);
            let list = ffx_battle::menu::bridge::ms_get_save_window(
                &mut left_mem,
                actor,
                u32::from(KIND_LEFT),
                count_at,
            );
            let n = left_mem.read::<u32>(count_at).min(32);
            for k in 0..n {
                if out.len() >= MAX_COMMANDS {
                    break;
                }
                let id: u16 = left_mem.read(list.wrapping_add(2 * k));
                if id == 0xff || id == 0 {
                    continue;
                }
                let use_res = check_command_use(&mut left_mem, actor, u32::from(id));
                if use_res == -4 {
                    continue;
                }
                let rec = ffx_battle::stat::bridge::ms_get_com_data(&mut left_mem, u32::from(id), 0);
                let (meta, power, formula) = read_cmd_meta(&left_mem, rec);
                let flags = (u8::from(use_res >= 0) * CMD_USABLE) | meta;
                out.push(CommandEntry {
                    id,
                    parent_id: 0xffff,
                    window_kind: KIND_LEFT,
                    flags,
                    mp_cost: 0,
                    item_count: 0,
                    power,
                    formula,
                });
            }
        }
    }

    // 4. Skip / Defend command (`MsMenuGetChrSkipCommand`).
    if out.len() < MAX_COMMANDS {
        let skip_mem = Overlay::new(source);
        #[allow(clippy::cast_possible_truncation)]
        let skip = ffx_battle::menu::bridge::ms_menu_get_chr_skip_command(&skip_mem, actor) as u16;
        if skip != 0 {
            out.push(CommandEntry {
                id: skip,
                parent_id: 0,
                window_kind: KIND_DEFEND,
                flags: CMD_USABLE | CMD_IS_DEFEND,
                mp_cost: 0,
                item_count: 0,
                power: 0,
                formula: 0,
            });
        }
    }

    out
}

pub fn read_state<S: Source>(source: &S, update: u32) -> State {
    let mem = Overlay::new(source);
    let override_on = override_active();
    let auto_battle = mem.read::<u32>(AUTO_BATTLE) == 1;
    let status = STATUS.get(&mem);
    let top = CHR_TOP.get(&mem);
    let in_battle = status == 1 && top != 0 && mem.read::<u32>(CTB_BASE) != 0;

    if !in_battle {
        ctrl()
            .lock()
            .unwrap_or_else(PoisonError::into_inner)
            .on_boundary(false, auto_battle, false, NO_ACTOR);
        return State {
            update,
            auto_battle,
            override_active: override_on,
            ..State::default()
        };
    }

    let open = mem.read::<u32>(BTL_WINDOW_OPEN) != 0;
    let depth = mem.read::<i8>(BTL_ACTION_DEPTH);
    let (actor, window_kind) = if open && depth >= 0 {
        let w = BTL_LEVELS + u32::from(depth.min(7).cast_unsigned()) * BTL_LEVEL_SIZE;
        let a = u8::try_from(mem.read::<i16>(w + 8).clamp(0, 255)).unwrap_or(NO_ACTOR);
        let wk = u8::try_from(mem.read::<i16>(w + 6).clamp(0, 255)).unwrap_or(0);
        (a, wk)
    } else {
        (NO_ACTOR, 0)
    };
    let command_missed = mem.read::<u32>(COMMAND_MISSED) == 1;

    let (turn_seq, turn_ready, in_flight) = {
        let mut c = ctrl().lock().unwrap_or_else(PoisonError::into_inner);
        c.on_boundary(true, auto_battle, open && depth >= 0, actor);
        (c.turn_seq, c.turn_ready(true), c.pending.is_some())
    };

    let (actor_str, actor_mag) = if u32::from(actor) < FIRST_MONSTER {
        let a = ms_get_chr(&mem, u32::from(actor));
        if a != 0 {
            (mem.read::<u8>(a.wrapping_add(0x5a8)), mem.read::<u8>(a.wrapping_add(0x5aa)))
        } else {
            (0, 0)
        }
    } else {
        (0, 0)
    };

    let enemies = read_enemies(&mem);
    let ctb: Vec<CtbEntry> = crate::battle::view()
        .turns
        .iter()
        .take(MAX_CTB)
        .filter(|t| t.actor != NO_ACTOR)
        .map(|t| CtbEntry {
            actor: t.actor,
            ticks: t.ticks,
        })
        .collect();

    let (swap_allowed, reserve, commands) = if open && depth >= 0 && u32::from(actor) < FIRST_MONSTER {
        let (sw, res) = read_reserve(source, u32::from(actor));
        let cmds = read_actor_commands(source, u32::from(actor));
        (sw, res, cmds)
    } else {
        (false, Vec::new(), Vec::new())
    };

    State {
        update,
        turn_seq,
        in_battle: true,
        auto_battle,
        override_active: override_on,
        turn_ready,
        command_missed,
        in_flight,
        swap_allowed,
        actor,
        depth,
        window_kind,
        actor_str,
        actor_mag,
        enemies,
        ctb,
        commands,
        reserve,
    }
}

/// Encode `s` into the `"FXAB"` binary format (`native/include/ffx_unity_battle.h`).
pub fn encode_into(out: &mut Vec<u8>, s: &State) {
    out.clear();
    let enemies = s.enemies.len().min(MAX_ENEMIES);
    let ctb = s.ctb.len().min(MAX_CTB);
    let cmds = s.commands.len().min(MAX_COMMANDS);
    let reserve = s.reserve.len().min(MAX_RESERVE);
    out.reserve(
        HEADER
            + enemies * ENEMY_RECORD
            + ctb * CTB_RECORD
            + cmds * CMD_RECORD
            + reserve * RESERVE_RECORD,
    );

    let mut flags = 0u8;
    if s.in_battle {
        flags |= FLAG_IN_BATTLE;
    }
    if s.auto_battle {
        flags |= FLAG_AUTO_BATTLE;
    }
    if s.override_active {
        flags |= FLAG_OVERRIDE_ACTIVE;
    }
    if s.turn_ready {
        flags |= FLAG_TURN_READY;
    }
    if s.command_missed {
        flags |= FLAG_COMMAND_MISSED;
    }
    if s.in_flight {
        flags |= FLAG_IN_FLIGHT;
    }
    if s.swap_allowed {
        flags |= FLAG_SWAP_ALLOWED;
    }

    out.extend_from_slice(&MAGIC.to_le_bytes());
    out.extend_from_slice(&VERSION.to_le_bytes());
    out.extend_from_slice(&(HEADER as u16).to_le_bytes());
    out.extend_from_slice(&s.update.to_le_bytes());
    out.extend_from_slice(&s.turn_seq.to_le_bytes());
    out.push(flags);
    out.push(s.actor);
    out.push(s.depth.to_le_bytes()[0]);
    out.push(s.window_kind);
    #[allow(clippy::cast_possible_truncation)]
    {
        out.push(enemies as u8);
        out.push(ctb as u8);
        out.extend_from_slice(&(cmds as u16).to_le_bytes());
        out.push(reserve as u8);
    }
    out.push(s.actor_str);
    out.push(s.actor_mag);
    out.push(0);

    for e in &s.enemies[..enemies] {
        out.push(e.index);
        out.push(e.traits);
        out.extend_from_slice(&e.monster_id.to_le_bytes());
        out.push(e.evasion);
        out.push(e.steal_count);
        out.push(e.steal_chance);
        out.push(e.elem_weak);
        out.push(e.elem_absorb);
        out.push(e.elem_immune);
        out.push(e.elem_half);
        out.push(0);
        out.extend_from_slice(&e.steal_common.to_le_bytes());
    }
    for t in &s.ctb[..ctb] {
        out.push(t.actor);
        out.push(0);
        out.extend_from_slice(&t.ticks.to_le_bytes());
    }
    for c in &s.commands[..cmds] {
        out.extend_from_slice(&c.id.to_le_bytes());
        out.extend_from_slice(&c.parent_id.to_le_bytes());
        out.push(c.window_kind);
        out.push(c.flags);
        out.extend_from_slice(&c.mp_cost.to_le_bytes());
        out.extend_from_slice(&c.item_count.to_le_bytes());
        out.push(c.power);
        out.push(c.formula);
    }
    for r in &s.reserve[..reserve] {
        out.push(r.index);
        out.push(r.flags);
        out.push(r.hp_pct);
        out.push(0);
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::HashMap;

    #[derive(Clone, Default)]
    struct SparseMem {
        pages: HashMap<u32, Box<[u8; 4096]>>,
    }

    impl SparseMem {
        fn put<T: Copy>(&mut self, addr: u32, v: T) {
            let bytes = unsafe {
                std::slice::from_raw_parts((&raw const v).cast::<u8>(), std::mem::size_of::<T>())
            };
            self.write_bytes(addr, bytes);
        }
    }

    impl Mem for SparseMem {
        fn read_bytes(&self, addr: u32, out: &mut [u8]) {
            for (i, dst) in out.iter_mut().enumerate() {
                let a = addr.wrapping_add(i as u32);
                *dst = self
                    .pages
                    .get(&(a >> 12))
                    .map_or(0, |p| p[(a as usize) & 0xfff]);
            }
        }

        fn write_bytes(&mut self, addr: u32, data: &[u8]) {
            for (i, &b) in data.iter().enumerate() {
                let a = addr.wrapping_add(i as u32);
                let page = self.pages.entry(a >> 12).or_insert_with(|| Box::new([0u8; 4096]));
                page[(a as usize) & 0xfff] = b;
            }
        }

        fn image_base(&self) -> u32 {
            ffx_bridge::IMAGE_BASE
        }
    }

    #[test]
    fn all_hooks_attach_to_ported_table_entries() {
        let mut table = ffx_host::ports::table();
        register(&mut table);
        for addr in [
            HOOK_MAIN_PAD,
            HOOK_STD_PAD,
            HOOK_TARGET_PAD,
            HOOK_PREPARE_PAD,
            HOOK_CHANGE_PAD,
            HOOK_LEFT_PAD,
            HOOK_RIGHT_PAD,
            HOOK_GIL_PAD,
        ] {
            let entry = table.get(addr).expect("hook address in table");
            assert!(
                matches!(entry.port, ffx_host::table::Port::Chain(_)),
                "{addr:#010x} must be chained"
            );
        }
    }

    fn setup_main_window(actor: u16, cmds: &[u16], initial_cursor: i16, missed: u32) -> (SparseMem, u32) {
        let mut mem = SparseMem::default();
        let w = BTL_LEVELS;
        let list = 0x2000_0000u32;
        for (i, &c) in cmds.iter().enumerate() {
            mem.put(list + (i as u32) * 2, c);
        }
        mem.put(AUTO_BATTLE, 1u32);
        mem.put(COMMAND_MISSED, missed);
        mem.put(BTL_WINDOW_OPEN, 1u32);
        mem.put(BTL_WINDOW_CHR, actor);
        mem.put(BTL_ACTION_DEPTH, 0i8);
        mem.put(w + 8, actor);
        mem.put(w + 0x0a, 1i8);
        mem.put(w + 0x0b, 0i8);
        mem.put(w + 0x20, list);
        mem.put(w + 0x38, 1i16);
        mem.put(w + 0x42, initial_cursor);
        mem.put(w + 0x44, cmds.len() as i16);
        mem.put(w + 0x88, SCROLL_DONE);
        (mem, w)
    }

    #[test]
    fn fallback_main_matches_ported_vanilla_autobattle() {
        for (case, cursor, missed, attack_ok) in [
            ("normal row 0", 0i16, 0u32, true),
            ("cursor reset from row 2", 2, 0, true),
            ("missed command -> defend", 0, 1, true),
            ("attack unusable -> force off", 0, 0, false),
        ] {
            let (mut vanilla, w) = setup_main_window(6, &[0x3000, 0x300d, 0x3005], cursor, missed);
            let mut ours = vanilla.clone();

            let mut vanilla_actions: Vec<(u32, Vec<u32>)> = Vec::new();
            let mut our_actions: Vec<(u32, Vec<u32>)> = Vec::new();

            let dispatch_test = |log: &mut Vec<(u32, Vec<u32>)>, m: &mut SparseMem, addr: u32, args: &[u32]| -> u32 {
                match addr {
                    FN_CHECK_CMD_USE => {
                        let cmd = args.get(1).copied().unwrap_or(0);
                        if cmd == 0x3000 && !attack_ok {
                            (-1i32).cast_unsigned()
                        } else {
                            0xfe
                        }
                    }
                    FN_GET_SKIP_CMD => 0x3004,
                    FN_SET_NEXT_ACTION | FN_SET_BTL_COMMAND | FN_FORCE_AUTO_OFF => {
                        log.push((addr, args.to_vec()));
                        if addr == FN_FORCE_AUTO_OFF {
                            m.put(AUTO_BATTLE, 0u32);
                        }
                        1
                    }
                    _ => 0,
                }
            };

            ffx_system::tolib::bridge::to_btl_get_main_pad(
                &mut vanilla,
                w,
                0x2000_1000,
                |m, addr, args| dispatch_test(&mut vanilla_actions, m, addr, args),
            );
            execute_fallback_main(&mut ours, w, &mut |m, addr, args| {
                dispatch_test(&mut our_actions, m, addr, args)
            });

            assert_eq!(our_actions, vanilla_actions, "case '{case}': fallback calls must match vanilla");
            assert_eq!(ours.read::<u32>(AUTO_BATTLE), vanilla.read::<u32>(AUTO_BATTLE), "case '{case}'");
            assert_eq!(ours.read::<i16>(w + 0x42), vanilla.read::<i16>(w + 0x42), "case '{case}'");
            assert_eq!(ours.read::<u16>(BTL_COMMAND_REC + 8), vanilla.read::<u16>(BTL_COMMAND_REC + 8), "case '{case}'");
        }
    }

    #[test]
    fn fallback_target_matches_ported_vanilla_target_pad() {
        let mut vanilla = SparseMem::default();
        let w = BTL_LEVELS + BTL_LEVEL_SIZE;
        vanilla.put(AUTO_BATTLE, 1u32);
        vanilla.put(BTL_ACTION_DEPTH, 1i8);
        vanilla.put(w + 2, 1u8);
        vanilla.put(w + 8, 4u16);
        vanilla.put(ACTION_CHR, 4u16);
        vanilla.put(TARGET_MODE, 0u32);
        vanilla.put(TARGET_SIDE, 1u16);
        vanilla.put(TARGET_INDEX, 0u16);
        vanilla.put(TARGET_COUNT, 2u16);
        vanilla.put(TARGET_LIST_PTR, TARGET_MONSTER_LIST);
        vanilla.put(TARGET_MONSTER_COUNT, 2u16);
        vanilla.put(TARGET_MONSTER_LIST, 1u32 << 20);
        vanilla.put(TARGET_MONSTER_LIST + 4, 1u32 << 21);
        vanilla.put(TARGET_SEL_MASK, 1u32 << 20);
        vanilla.put(TARGET_CHR, 20u16);

        let mut ours = vanilla.clone();
        ffx_system::btl::bridge::get_target_pad(&mut vanilla, w, |_, addr, _| {
            if addr == 0x0078_0ce0 { 0 } else { 1 }
        });

        let mut pending = Some(PendingAction {
            turn_seq: 1,
            actor: 4,
            mode: MODE_FALLBACK,
            parent_id: 0,
            cmd_id: 0x3000,
            target_actor: TARGET_DEFAULT,
            stage: FlightStage::NeedTarget,
            ticks: 0,
        });
        assert_eq!(step_target_pad(&mut ours, w, &mut pending, |_, _, _| 1), PadOutcome::PassThrough);
        assert_eq!(pending.unwrap().stage, FlightStage::Done);
    }

    #[test]
    fn custom_command_picks_submenu_and_specific_target() {
        let (mut mem, w0) = setup_main_window(6, &[0x3000, 0x300d, 0x3005], 0, 0);
        let mut pending = Some(PendingAction {
            turn_seq: 1,
            actor: 6,
            mode: MODE_COMMAND,
            parent_id: 0x300d,
            cmd_id: 0x3017,
            target_actor: 21,
            stage: FlightStage::NeedMain,
            ticks: 0,
        });
        let o1 = step_main_pad(&mut mem, w0, &mut pending, |_, addr, _| match addr {
            FN_CHECK_CMD_USE => 1,
            FN_SET_NEXT_ACTION => 1,
            _ => 0,
        });
        assert_eq!(o1, PadOutcome::Intercepted);
        assert_eq!(pending.unwrap().stage, FlightStage::NeedSub);

        let w1 = BTL_LEVELS + BTL_LEVEL_SIZE;
        let sub_list = 0x2000_2000u32;
        mem.put(sub_list, 0x3016u16);
        mem.put(sub_list + 2, 0x3017u16);
        mem.put(BTL_ACTION_DEPTH, 1i8);
        mem.put(w1 + 8, 6u16);
        mem.put(w1 + 0x0a, 1i8);
        mem.put(w1 + 0x20, sub_list);
        mem.put(w1 + 0x44, 2i16);
        mem.put(w1 + 0x88, SCROLL_DONE);

        let o2 = step_sub_pad(&mut mem, w1, false, &mut pending, |_, addr, _| match addr {
            FN_CHECK_CMD_USE => 0xfe,
            FN_SET_NEXT_ACTION => 1,
            _ => 0,
        });
        assert_eq!(o2, PadOutcome::Intercepted);
        assert_eq!(pending.unwrap().stage, FlightStage::NeedTarget);

        let w2 = BTL_LEVELS + 2 * BTL_LEVEL_SIZE;
        mem.put(BTL_ACTION_DEPTH, 2i8);
        mem.put(w2 + 2, 1u8);
        mem.put(w2 + 8, 6u16);
        mem.put(ACTION_CHR, 6u16);
        mem.put(TARGET_MODE, 0u32);
        mem.put(TARGET_SIDE, 1u16);
        mem.put(TARGET_SWITCHABLE, 1u16);
        mem.put(TARGET_MONSTER_COUNT, 2u16);
        mem.put(TARGET_MONSTER_LIST, 1u32 << 20);
        mem.put(TARGET_MONSTER_LIST + 4, 1u32 << 21);
        mem.put(TARGET_SEL_MASK, 1u32 << 20);

        let mut target_bits = 0u32;
        let o3 = step_target_pad(&mut mem, w2, &mut pending, |_, addr, args| {
            if addr == FN_SET_BTL_TARGET {
                target_bits = args[1];
            }
            1
        });
        assert_eq!(o3, PadOutcome::Intercepted);
        assert_eq!(pending.unwrap().stage, FlightStage::Done);
        assert_eq!(target_bits, 1u32 << 21);
        assert_eq!(mem.read::<u16>(TARGET_CHR), 21);
    }

    #[test]
    fn swap_mode_opens_change_window_and_swaps_in_thief() {
        let (mut mem, w0) = setup_main_window(0, &[0x3000, 0x300d], 0, 0);
        let mut pending = Some(PendingAction {
            turn_seq: 1,
            actor: 0, // Tidus swaps in Rikku (6)
            mode: MODE_SWAP,
            parent_id: 0,
            cmd_id: 0,
            target_actor: 6,
            stage: FlightStage::NeedMain,
            ticks: 0,
        });
        let mut opened_change = false;
        let o1 = step_main_pad(&mut mem, w0, &mut pending, |_, addr, args| {
            if addr == FN_GET_SAVE_CHR_SUMMON {
                return 0;
            }
            if addr == FN_SET_NEXT_ACTION && args == [0, CMD_CHANGE] {
                opened_change = true;
                return 1;
            }
            0
        });
        assert_eq!(o1, PadOutcome::Intercepted);
        assert!(opened_change);
        assert_eq!(pending.unwrap().stage, FlightStage::NeedSwap);

        let w1 = BTL_LEVELS + BTL_LEVEL_SIZE;
        let res_list = 0x2000_3000u32;
        mem.put(res_list, 3u16); // Kimahri
        mem.put(res_list + 2, 6u16); // Rikku
        mem.put(CHANGE_COUNT, 2i32);
        mem.put(BTL_ACTION_DEPTH, 1i8);
        mem.put(w1 + 8, 0u16);
        mem.put(w1 + 0x20, res_list);

        let mut swapped_to = 0xffu32;
        let o2 = step_change_pad(&mut mem, w1, &mut pending, |_, addr, args| {
            if addr == FN_CHECK_CMD_USE {
                return 0xff;
            }
            if addr == FN_SET_NEXT_ACTION {
                swapped_to = args[1];
                return 1;
            }
            0
        });
        assert_eq!(o2, PadOutcome::Intercepted);
        assert_eq!(swapped_to, 6);
        assert_eq!(mem.read::<i16>(w1 + 0x42), 1);
        assert_eq!(pending.unwrap().stage, FlightStage::Done);
    }

    #[test]
    fn controller_enforces_one_choice_per_turn_and_instant_f4_off_handover() {
        let mut c = Controller::default();
        c.on_boundary(true, true, true, 6);
        assert!(c.turn_ready(true));
        let seq = c.turn_seq;
        assert!(c.submit(seq, 6, MODE_COMMAND, 0x300d, 0x3017, 20));
        assert!(!c.turn_ready(true));
        assert!(!c.submit(seq, 6, MODE_FALLBACK, 0, 0, TARGET_DEFAULT));
        c.on_boundary(true, false, true, 6);
        assert!(c.pending.is_none());
        c.on_boundary(true, true, false, NO_ACTOR);
        c.on_boundary(true, true, true, 4);
        assert!(c.turn_seq > seq);
        assert!(c.turn_ready(true));
    }

    #[test]
    fn encode_roundtrips_header_enemies_ctb_commands_and_reserve() {
        let st = State {
            update: 42,
            turn_seq: 7,
            in_battle: true,
            auto_battle: true,
            override_active: true,
            turn_ready: true,
            command_missed: false,
            in_flight: false,
            swap_allowed: true,
            actor: 0,
            depth: 0,
            window_kind: 0,
            actor_str: 45,
            actor_mag: 18,
            enemies: vec![EnemyTrait {
                index: 21,
                traits: TRAIT_CHEST | TRAIT_STEALABLE,
                monster_id: MONSTER_TREASURE_CHEST,
                evasion: 0,
                steal_count: 0,
                steal_chance: 255,
                elem_weak: 0,
                elem_absorb: 0,
                elem_immune: 0,
                elem_half: 0,
                steal_common: 0,
            }],
            ctb: vec![CtbEntry { actor: 0, ticks: 0 }],
            commands: vec![CommandEntry {
                id: 0x3016,
                parent_id: 0x300e,
                window_kind: 3,
                flags: CMD_USABLE | CMD_IS_STEAL,
                mp_cost: 0,
                item_count: 0,
                power: 0,
                formula: 0,
            }],
            reserve: vec![ReserveEntry {
                index: 6,
                flags: RES_CAN_ACT | RES_CAN_STEAL | RES_CAN_MUG,
                hp_pct: 100,
            }],
        };
        let mut buf = Vec::new();
        encode_into(&mut buf, &st);
        assert_eq!(buf.len(), HEADER + ENEMY_RECORD + CTB_RECORD + CMD_RECORD + RESERVE_RECORD);
        assert_eq!(&buf[0..4], b"FXAB");
        assert_eq!(u16::from_le_bytes([buf[6], buf[7]]), HEADER as u16);
        assert_eq!(buf[16] & FLAG_SWAP_ALLOWED, FLAG_SWAP_ALLOWED);
        assert_eq!(buf[24], 1); // reserve_count
        assert_eq!(buf[25], 45); // actor_str
        assert_eq!(buf[26], 18); // actor_mag
    }
}
