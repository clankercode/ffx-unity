// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B598, mp-native-routes): the battle functions ffx-rust used to call directly.

//! The multiplayer battle sync hooks ten game functions that `ffx-rust` ran without its function
//! table, so a [`Table::chain`] on them never fired. Two carried patches route them:
//! `docs/upstream/ffx-rust-battle-hook-routes.patch` the first six, `ffx-rust-duel-hook-routes.patch` the four a
//! duel needs (lane mp-duel-six-actor-spike). This module names them and, only
//! under `--hook-census`, chains a link on each that does nothing but go on, so a run's census shows
//! that each still fires. The tests below drive every route on a bare executor (no game needed).
//!
//! What a link gets: `args.stack` holds the original's words first, then zeros (the callers pad).
//! A link on a script native (the two randoms) gets `(worker, args, stack)`; one that does not go on
//! must take the native's arguments off the script stack itself (`Native_Random` pops one,
//! `Native_Random16` none).

use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `MsRegistInputCue(chr, prio, turn, flag)`: a turn is accepted (not 0) or the cue is full (0).
pub const MS_REGIST_INPUT_CUE: u32 = 0x007b_2430;
/// `MsCheckAutoInput(i, actor)`: not 0 when the actor picks its own command, else its menu opens.
pub const MS_CHECK_AUTO_INPUT: u32 = 0x0079_2120;
/// `MsEffectLimitStart(i)`: an overdrive's window opens.
pub const MS_EFFECT_LIMIT_START: u32 = 0x007a_fd30;
/// `MsEffectLimitSync(i)`: below 0 while that window is up.
pub const MS_EFFECT_LIMIT_SYNC: u32 = 0x007a_fde0;
/// `Native_Random(worker, args, stack)`: script native `0x00a6`, `(n)` -> `0..n`.
pub const NATIVE_RANDOM: u32 = 0x0085_7400;
/// `Native_Random16(worker, args, stack)`: script native `0x00a9`, 16 random bits.
pub const NATIVE_RANDOM16: u32 = 0x0085_7680;

/// `MsGetChrBit(chr, selector, all, any)`: a set of actors as bits.
pub const MS_GET_CHR_BIT: u32 = ffx_battle::actor::bridge::MS_GET_CHR_BIT;
/// `MsGetBattleEndStatus()`: 0 while the battle goes on, else how it ended.
pub const MS_GET_BATTLE_END_STATUS: u32 = ffx_battle::menu::bridge::MS_GET_BATTLE_END_STATUS;
/// `MsSetRamChr(_, chr)`: actor `chr` set up for the battle.
pub const MS_SET_RAM_CHR: u32 = ffx_battle::save_param::bridge::MS_SET_RAM_CHR;
/// `MsCalcChrDirAll()`: the direction every actor faces as the battle begins.
pub const MS_CALC_CHR_DIR_ALL: u32 = ffx_battle::read::bridge::MS_CALC_CHR_DIR_ALL;

/// All ten.
pub const ROUTED: [u32; 10] = [
    MS_REGIST_INPUT_CUE,
    MS_CHECK_AUTO_INPUT,
    MS_EFFECT_LIMIT_START,
    MS_EFFECT_LIMIT_SYNC,
    NATIVE_RANDOM,
    NATIVE_RANDOM16,
    MS_GET_CHR_BIT,
    MS_GET_BATTLE_END_STATUS,
    MS_SET_RAM_CHR,
    MS_CALC_CHR_DIR_ALL,
];

fn pass(e: &mut Exec, args: &Args, next: Next) -> Ret {
    next.call(e, args)
}

/// Under `--hook-census` only: a link that goes on, on each routed function, for the census to count.
pub fn register(table: &mut Table) {
    if crate::hook_census::enabled() {
        chain_all(table);
    }
}

fn chain_all(table: &mut Table) {
    for addr in ROUTED {
        assert!(table.chain(addr, Link::Rust(pass)), "no port at {addr:#x}");
    }
}

#[cfg(test)]
mod tests {
    use std::cell::{Cell, RefCell};

    use ffx_battle::{actor, atel, command, effect, menu, rng, state};
    use ffx_bridge::Mem as _;
    use ffx_script::vm::{bridge::run, stack};

    use super::*;

    /// The game's callers of the routed functions.
    const MS_BATTLE_PROCESS_ORDER: u32 = 0x0079_0fb0;
    const MS_BATTLE_PROCESS_INPUT_CUE: u32 = 0x0079_2a90;
    const MS_EFFECT_LIMIT_CHECK: u32 = 0x007a_fc90;
    const MS_EFFECT_START: u32 = 0x0078_8480;
    /// `TOSetBtlActiveChr(i)`: the actor's menu opens.
    const TO_SET_BTL_ACTIVE_CHR: u32 = 0x0089_bb10;
    /// `Sg_FilterSub`: the overdrive's darkening, which needs the graphics state.
    const SG_FILTER_SUB: u32 = 0x0082_cc80;
    /// `Native_GetWorkerX`: a script native with a float result.
    const NATIVE_GET_WORKER_X: u32 = 0x0085_bb80;

    /// The tests' own memory, past the executor's heap: actors, a command table, the native table, a
    /// script stack.
    const BASE: u32 = 0x4000_0000;
    const ACTORS: u32 = BASE;
    const COMMANDS: u32 = BASE + 0x2_0000;
    const NATIVES: u32 = BASE + 0x2_1000;
    const STACK: u32 = BASE + 0x2_4000;
    const WORKER: u32 = BASE + 0x2_5000;

    thread_local! {
        /// Each call the recording links saw: the address and its first four words.
        static SEEN: RefCell<Vec<(u32, [u32; 4])>> = const { RefCell::new(Vec::new()) };
        /// What [`answer`] and [`answer_float`] return.
        static ANSWER: Cell<u32> = const { Cell::new(0) };
    }

    fn note(e: &Exec, args: &Args, next: Next) {
        let w = std::array::from_fn(|i| args.stack.get(i).copied().unwrap_or(0));
        let addr = next.addr(e);
        SEEN.with_borrow_mut(|s| s.push((addr, w)));
    }

    /// Records the call and goes on.
    fn forward(e: &mut Exec, args: &Args, next: Next) -> Ret {
        note(e, args, next);
        next.call(e, args)
    }

    /// Records the call and answers for the function.
    fn answer(e: &mut Exec, args: &Args, next: Next) -> Ret {
        note(e, args, next);
        Ret::eax(ANSWER.get())
    }

    /// [`answer`] with a float result, `ANSWER` halves.
    fn answer_float(e: &mut Exec, args: &Args, next: Next) -> Ret {
        note(e, args, next);
        Ret::st0(f64::from(ANSWER.get()) / 2.0)
    }

    type Hook = fn(&mut Exec, &Args, Next) -> Ret;

    /// ffx-rust's ports with `hooks`, on a bare image with the actors' memory in place.
    fn exec(hooks: &[(u32, Hook)]) -> Exec {
        let mut table = ffx_host::ports::ported();
        for &(addr, f) in hooks {
            assert!(table.chain(addr, Link::Rust(f)), "no port at {addr:#x}");
        }
        SEEN.with_borrow_mut(Vec::clear);
        let e = crate::test_support::test_exec(table);
        e.arena().map(BASE, 0x3_0000, "battle_routes_test").unwrap();
        actor::bridge::CHR_TOP.set(&mut e.mem(), ACTORS);
        actor::bridge::MON_TOP.set(&mut e.mem(), actor_at(actor::FIRST_MONSTER));
        // no camera script runs here: its requests are refused at once
        atel::bridge::CAMERA_LOCK.set(&mut e.mem(), 1u8);
        e
    }

    fn call(e: &mut Exec, addr: u32, words: &[u32]) -> u32 {
        let r = e.call_cdecl(addr, words);
        assert!(e.stopped().is_none(), "{addr:#x} stopped: {:?}", e.stopped());
        r.unwrap()
    }

    /// The recorded calls of `addr`.
    fn seen(addr: u32) -> Vec<[u32; 4]> {
        SEEN.with_borrow(|s| s.iter().filter(|c| c.0 == addr).map(|c| c.1).collect())
    }

    const fn actor_at(i: u32) -> u32 {
        ACTORS + i * actor::ACTOR_SIZE
    }

    // ---- MsRegistInputCue

    /// Actor 3 is due: the order step accepts its turn.
    fn order(hooks: &[(u32, Hook)]) -> Exec {
        let mut e = exec(hooks);
        let a = actor_at(3);
        e.mem().write(a + 0xdc8, 1u8);
        e.mem().write(a + 0xdd6, 1u8);
        call(&mut e, MS_BATTLE_PROCESS_ORDER, &[]);
        e
    }

    fn cues(e: &Exec) -> (i8, [u8; 5]) {
        let m = e.mem();
        (state::bridge::INPUT_CUE_COUNT.get(&m), m.read(state::bridge::INPUT_CUE.ptr(&m).addr))
    }

    #[test]
    fn regist_input_cue_fires_and_can_be_refused() {
        let plain = order(&[]);
        let hooked = order(&[(MS_REGIST_INPUT_CUE, forward)]);
        assert_eq!(seen(MS_REGIST_INPUT_CUE), [[3, 0, 1, 0]]);
        assert_eq!(cues(&plain), (1, [3, 0, 1, 0, 0]), "the turn's entry");
        assert_eq!(cues(&hooked), cues(&plain), "a link that goes on changes nothing");
        // +0x6f0: the overdrive modes the accepted turn earned (MsLimitTypeTurnCheck, right after)
        let earned = |e: &Exec| e.mem().read::<u32>(actor_at(3) + 0x6f0);
        assert_eq!(earned(&hooked), earned(&plain));

        ANSWER.set(0);
        let refused = order(&[(MS_REGIST_INPUT_CUE, answer)]);
        assert_eq!(seen(MS_REGIST_INPUT_CUE).len(), 1);
        assert_eq!(cues(&refused).0, 0, "the link's answer is what the order step gets");
        assert_eq!(earned(&refused), 0);
    }

    // ---- MsCheckAutoInput

    /// Actor 0's turn starts, one monster standing; `auto` is its `+0xdf3`. The menu's opening is
    /// recorded, not run.
    fn input_cue(auto: u8, hooks: &[(u32, Hook)]) -> Exec {
        let mut all = vec![(TO_SET_BTL_ACTIVE_CHR, answer as Hook)];
        all.extend_from_slice(hooks);
        let mut e = exec(&all);
        let mut m = e.mem();
        menu::bridge::PARTY.set(&mut m, [0, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff]);
        for a in [actor_at(0), actor_at(actor::FIRST_MONSTER)] {
            for o in [0xdc8, 0xdd2, 0xdd3] {
                m.write(a + o, 1u8);
            }
            m.write(a + 0x5d0, 100i32); // HP
            m.write(a + 0x594, 100i32);
        }
        // the turn's opening request went out already
        m.write(actor_at(0) + 0xdf7, 1u8);
        m.write(actor_at(0) + 0xdf3, auto);
        state::bridge::INPUT_CUE_COUNT.set(&mut m, 1i8);
        call(&mut e, MS_BATTLE_PROCESS_INPUT_CUE, &[]);
        e
    }

    #[test]
    fn check_auto_input_fires_and_decides_the_menu() {
        input_cue(0, &[]);
        assert_eq!(seen(TO_SET_BTL_ACTIVE_CHR).len(), 1, "a player's actor gets its menu");
        input_cue(0, &[(MS_CHECK_AUTO_INPUT, forward)]);
        assert_eq!(seen(MS_CHECK_AUTO_INPUT), [[0, actor_at(0), 0, 0]]);
        assert_eq!(seen(TO_SET_BTL_ACTIVE_CHR).len(), 1, "a link that goes on changes nothing");
        // an automatic actor whose link says "not automatic" gets a menu (a seated fiend)
        ANSWER.set(0);
        input_cue(1, &[(MS_CHECK_AUTO_INPUT, answer)]);
        assert_eq!(seen(MS_CHECK_AUTO_INPUT).len(), 1);
        assert_eq!(seen(TO_SET_BTL_ACTIVE_CHR).len(), 1);
    }

    // ---- MsEffectLimitStart, MsEffectLimitSync

    /// `MsEffectLimitCheck` for actor 1 with a command of kind `kind` (`+0x58`).
    fn limit_check(kind: u8, hooks: &[(u32, Hook)]) -> (u32, u16) {
        let mut e = exec(hooks);
        let mut m = e.mem();
        ffx_kernel::bridge::COMMAND.set(&mut m, COMMANDS);
        // one segment of one record: first, last, stride, strings, data
        m.write(COMMANDS, 1u16);
        m.write(COMMANDS + 8, [0u16, 0, 0x60, 0x60]);
        m.write(COMMANDS + 0x10, 0x20u32);
        m.write(COMMANDS + 0x20 + 0x58, kind);
        m.write(actor_at(1) + 0xf5c, 0x3000u16);
        assert_eq!(command::bridge::record(&mut m, 0x3000), COMMANDS + 0x20);
        let r = call(&mut e, MS_EFFECT_LIMIT_CHECK, &[1, actor_at(1)]);
        (r, e.mem().read(actor_at(1) + 0xd24))
    }

    #[test]
    fn effect_limit_start_fires_for_an_overdrive_only() {
        let plain = limit_check(0x20, &[]);
        assert_eq!(plain, (0xc, 1), "the window's state, and its flag up");
        assert_eq!(limit_check(0x20, &[(MS_EFFECT_LIMIT_START, forward)]), plain);
        assert_eq!(seen(MS_EFFECT_LIMIT_START), [[1, 0, 0, 0]]);
        assert_eq!(limit_check(0, &[(MS_EFFECT_LIMIT_START, forward)]), (0xb, 0));
        assert_eq!(seen(MS_EFFECT_LIMIT_START).len(), 0);
        // a link that does not go on: no window opens here
        assert_eq!(limit_check(0x20, &[(MS_EFFECT_LIMIT_START, answer)]), (0xc, 0));
    }

    /// One `MsEffectStart` with actor 1 waiting on its window (`+0xdfb` 0xc), the window's flag `up`:
    /// the state after, and the darkening's step.
    fn limit_wait(up: u16, hooks: &[(u32, Hook)]) -> (u8, i8) {
        let mut all = vec![(SG_FILTER_SUB, answer as Hook)];
        all.extend_from_slice(hooks);
        let mut e = exec(&all);
        e.mem().write(actor_at(1) + 0xdfb, 0xcu8);
        e.mem().write(actor_at(1) + 0xd24, up);
        call(&mut e, MS_EFFECT_START, &[]);
        (e.mem().read(actor_at(1) + 0xdfb), effect::bridge::LIMIT_FADE.get(&e.mem()))
    }

    #[test]
    fn effect_limit_sync_fires_and_holds_the_window() {
        assert_eq!(limit_wait(1, &[]), (0xc, 1));
        assert_eq!(limit_wait(0, &[]), (0xd, 0));
        for up in [1, 0] {
            let hooked = limit_wait(up, &[(MS_EFFECT_LIMIT_SYNC, forward)]);
            assert_eq!(seen(MS_EFFECT_LIMIT_SYNC), [[1, 0, 0, 0]]);
            assert_eq!(hooked, limit_wait(up, &[]), "a link that goes on changes nothing");
        }
        // the link's answer rules: held with the window gone, let go with it up
        ANSWER.set(u32::MAX);
        assert_eq!(limit_wait(0, &[(MS_EFFECT_LIMIT_SYNC, answer)]), (0xc, 1));
        ANSWER.set(0);
        assert_eq!(limit_wait(1, &[(MS_EFFECT_LIMIT_SYNC, answer)]), (0xd, 0));
    }

    // ---- the script natives

    const MULTIPLIER: u32 = 0x5d58_8b65;
    const XOR: u16 = 0x1234;
    const SEED: u32 = 0x1357_9bdf;

    /// Runs `Script_FinishNative` for a native whose result function (`slot`: 8 float, 0xc integer)
    /// is `f`, with `arg` on the script stack. The stack's depth, top slot and its kind, and
    /// generator 2's state after.
    fn native(f: u32, slot: u32, arg: u32, hooks: &[(u32, Hook)]) -> (i32, u32, u8, u32) {
        const ID: u32 = 0xa6;
        let mut e = exec(hooks);
        let mut m = e.mem();
        run::NATIVE_TABLES.set(&mut m, NATIVES);
        m.write(NATIVES + (ID << 4) + slot, f);
        rng::bridge::STATES.ptr(&m).at(2).set(&mut m, SEED);
        rng::bridge::MULTIPLIERS.ptr(&m).at(2).set(&mut m, MULTIPLIER);
        rng::bridge::XORS.ptr(&m).at(2).set(&mut m, XOR);
        m.write(STACK + stack::DEPTH, 1i32);
        m.write(STACK + stack::VALUES, arg);
        m.write(STACK + stack::KINDS, stack::INT);
        call(&mut e, run::FINISH_NATIVE, &[ID, WORKER, WORKER + 0x100, STACK]);
        let m = e.mem();
        let depth: i32 = m.read(STACK + stack::DEPTH);
        let top = depth.cast_unsigned().wrapping_sub(1);
        (
            depth,
            m.read(STACK + stack::VALUES + 4 * top),
            m.read(STACK + stack::KINDS + top),
            rng::bridge::STATES.ptr(&m).at(2).get(&m),
        )
    }

    /// A link that answers `Native_Random` whole: its argument off the script stack, a fixed value.
    fn answer_random(e: &mut Exec, args: &Args, next: Next) -> Ret {
        note(e, args, next);
        ffx_script::vm::bridge::atel_pop_stack_integer(&mut e.mem(), args.stack[2]);
        Ret::eax(ANSWER.get())
    }

    #[test]
    fn script_randoms_fire_and_can_be_replaced() {
        let next = rng::step_indexed(SEED, MULTIPLIER, XOR);
        let draw = rng::output(next) & 0xffff;
        for (f, arg, want, depth) in
            [(NATIVE_RANDOM, 100, (draw * 100) >> 16, 1), (NATIVE_RANDOM16, 100, draw, 2)]
        {
            let plain = native(f, 0xc, arg, &[]);
            assert_eq!(plain, (depth, want, stack::INT, next), "{f:#x} draws from generator 2");
            assert_eq!(native(f, 0xc, arg, &[(f, forward)]), plain, "{f:#x}: a link that goes on");
            // the worker that asked is the first word: what a private AI stream needs to know
            assert_eq!(seen(f), [[WORKER, WORKER + 0x100, STACK, 0]]);
        }
        ANSWER.set(77);
        let fixed = native(NATIVE_RANDOM, 0xc, 100, &[(NATIVE_RANDOM, answer_random)]);
        assert_eq!(fixed, (1, 77, stack::INT, SEED), "the link's value, and no draw");
        let fixed = native(NATIVE_RANDOM16, 0xc, 100, &[(NATIVE_RANDOM16, answer)]);
        assert_eq!(fixed, (2, 77, stack::INT, SEED));
    }

    /// The same for a native whose result comes back in `ST0`: the patch covers both kinds.
    #[test]
    fn a_float_native_can_be_replaced_too() {
        ANSWER.set(5);
        let got = native(NATIVE_GET_WORKER_X, 8, 0, &[(NATIVE_GET_WORKER_X, answer_float)]);
        assert_eq!(got, (2, 2.5f32.to_bits(), stack::FLOAT, SEED));
        assert_eq!(seen(NATIVE_GET_WORKER_X).len(), 1);
    }

    // ---- the four of a duel

    /// `Battle_FirstSelectedActor(chr, selector, all, any)`: the first actor of a set, or -1.
    const FIRST_SELECTED_ACTOR: u32 = 0x0079_47f0;
    /// `MsGetCursorTarget(chr, selector, command, event)`: a set of actors a command can be aimed at.
    const GET_CURSOR_TARGET: u32 = 0x0079_9820;

    #[test]
    fn chr_bit_fires_for_rust_callers_and_can_be_replaced() {
        let ask = |hooks: &[(u32, Hook)]| {
            let mut e = exec(hooks);
            [2, 4].into_iter().for_each(|i| e.mem().write(actor_at(i) + 0xdc8, 1u8));
            [call(&mut e, FIRST_SELECTED_ACTOR, &[1, 0xffff_fff2, 0, 0]), call(&mut e, MS_GET_CHR_BIT, &[1, 0xffff_fff2, 0, 0])]
        };
        assert_eq!(ask(&[]), [2, 0x14]);
        assert_eq!(ask(&[(MS_GET_CHR_BIT, forward)]), [2, 0x14], "a link that goes on changes nothing");
        // once for the Rust caller and once for the call by address: the link's `next` does not come back to it
        assert_eq!(seen(MS_GET_CHR_BIT), [[1, 0xffff_fff2, 0, 0]; 2]);
        ANSWER.set(0x20);
        assert_eq!(ask(&[(MS_GET_CHR_BIT, answer)]), [5, 0x20]);
        // the port that aims commands: the same way
        let mut e = exec(&[(MS_GET_CHR_BIT, forward)]);
        call(&mut e, GET_CURSOR_TARGET, &[1, 0xffff_fff1, COMMANDS, 0]);
        assert_eq!(seen(MS_GET_CHR_BIT), [[1, 0xffff_fff1, 0, 1]]);
    }

    #[test]
    fn battle_end_status_fires_and_decides_the_end() {
        /// `MsBattleProcess_Status`: 1 becomes 2 once the battle is over.
        const PROCESS_STATUS: u32 = 0x0079_17d0;
        let status = |hooks: &[(u32, Hook)]| {
            let mut e = exec(hooks);
            // actor 0 fights a monster
            menu::bridge::PARTY.set(&mut e.mem(), [0, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff]);
            for a in [actor_at(0), actor_at(actor::FIRST_MONSTER)] {
                [0xdc8, 0xdd2, 0xdd3].into_iter().for_each(|o| e.mem().write(a + o, 1u8));
                e.mem().write(a + 0x5d0, 100i32);
            }
            state::bridge::STATUS.set(&mut e.mem(), 1);
            call(&mut e, PROCESS_STATUS, &[]);
            state::bridge::STATUS.get(&e.mem())
        };
        assert_eq!(status(&[]), 1, "both stand");
        assert_eq!(status(&[(MS_GET_BATTLE_END_STATUS, forward)]), 1);
        assert_eq!(seen(MS_GET_BATTLE_END_STATUS), [[0; 4]]);
        ANSWER.set(2);
        assert_eq!(status(&[(MS_GET_BATTLE_END_STATUS, answer)]), 2);
    }

    #[test]
    fn set_ram_chr_fires_for_each_actor_set_up() {
        /// `MsSetRamMonData()`: the monsters in use set up.
        const SET_RAM_MON_DATA: u32 = 0x0079_cb10;
        ANSWER.set(0);
        let mut e = exec(&[(MS_SET_RAM_CHR, answer)]);
        [0x14, 0x17].into_iter().for_each(|i| e.mem().write(actor_at(i) + 0x10, 1u8));
        call(&mut e, SET_RAM_MON_DATA, &[]);
        assert_eq!(seen(MS_SET_RAM_CHR), [[0, 0x14, 0, 0], [0, 0x17, 0, 0]]);
    }

    /// The step of the load that sets the party up starts with the directions. The run ends in the link: the rest of the
    /// step needs the game's files.
    #[test]
    fn calc_chr_dir_all_fires_in_the_load() {
        /// `MsBtlReadManage()`: a step of the load.
        const READ_MANAGE: u32 = 0x0078_3020;
        fn last(e: &mut Exec, args: &Args, next: Next) -> Ret {
            note(e, args, next);
            e.shared().stop_all(ffx_host::exec::Stop::Failed("seen".into(), 0));
            Ret::eax(0)
        }
        let mut e = exec(&[(MS_CALC_CHR_DIR_ALL, last)]);
        state::bridge::STATUS.set(&mut e.mem(), 0x0a);
        let _ = e.call_cdecl(READ_MANAGE, &[]);
        assert_eq!(seen(MS_CALC_CHR_DIR_ALL).len(), 1);
    }

    #[test]
    fn the_census_links_find_every_port() {
        chain_all(&mut ffx_host::ports::table());
    }
}
