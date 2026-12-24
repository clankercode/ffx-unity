// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B611, mp-battle-api).

//! The rules of the house while a battle is shared: the other games wait for this one, and play the same battle.
//!
//! Once [`enforce`]d, and only from a shared battle's asking to its end:
//! - the game's clock runs at ×1, whatever speed was asked for ([`crate::media::set_requested_speed`]), and the PC
//!   port's own speed booster (F1) is off;
//! - nothing parks the game (`crate::game`: a pause asked for is refused, one that was held lets go), and the game's own
//!   pause does not open;
//! - Supercharge (F2), which heals and strengthens the party of this game only, is off.
//!
//! What the player had comes back when the battle is shared no more, for whatever reason. A disarm is enough: there is no
//! shared battle then. It is a switch because a test that drives a battle steps the game by its pause.

use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, Ordering};

use ffx_battle::input::bridge::CHEAT_POWERUP;
use ffx_bridge::Global;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `g_SpdCtrl` level (0 off, 1 ×2, 2 ×4).
const BOOSTER_LEVEL: Global<u32> = Global::new(0x00ce_82b4);
/// `g_PauseRequest`: the main loop runs `Pause_Update`, which opens the pause, while it is set; and `g_PauseEntered`.
const PAUSE_REQUEST: Global<u32> = Global::new(0x0134_0850);
const PAUSE_ENTERED: Global<u32> = Global::new(0x0134_084c);

static ON: AtomicBool = AtomicBool::new(false);
/// A battle is shared, or asked for ([`super::drive::change`] keeps it).
pub(super) static SHARING: AtomicBool = AtomicBool::new(false);
/// What the player had, while the rules hold: the booster's level and Supercharge.
static HAD: Mutex<Option<[u32; 2]>> = Mutex::new(None);

/// Whether the rules hold in the shared battles from now on.
pub fn enforce(on: bool) {
    ON.store(on, Ordering::Release);
}

/// Whether they hold now.
pub fn enforced() -> bool {
    ON.load(Ordering::Acquire) && SHARING.load(Ordering::Acquire)
}

pub(super) fn register(table: &mut Table) {
    assert!(table.chain(crate::hidden::ANIMATE, Link::Rust(on_animate)));
}

/// Around the frame's work, in which the game reads its keys: a key pressed there never counts for an update.
fn on_animate(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        keep(e);
    }
    let ret = next.call(e, args);
    if e.is_main() {
        keep(e);
    }
    ret
}

fn keep(e: &mut Exec) {
    let on = enforced();
    let mut had = HAD.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
    if !on && had.is_none() {
        return;
    }
    let mut mem = e.mem();
    if on {
        if had.is_none() {
            *had = Some([BOOSTER_LEVEL.get(&mem), CHEAT_POWERUP.get(&mem)]);
            crate::media::apply_speed(&e.shared().clock);
        }
        BOOSTER_LEVEL.set(&mut mem, 0);
        CHEAT_POWERUP.set(&mut mem, 0);
        if PAUSE_ENTERED.get(&mem) == 0 {
            PAUSE_REQUEST.set(&mut mem, 0);
        }
    } else if let Some([level, powerup]) = had.take() {
        BOOSTER_LEVEL.set(&mut mem, level);
        CHEAT_POWERUP.set(&mut mem, powerup);
        crate::media::apply_speed(&e.shared().clock);
    }
}

/// The game stopped: its memory is gone.
pub(super) fn reset() {
    ON.store(false, Ordering::Release);
    *HAD.lock().unwrap_or_else(std::sync::PoisonError::into_inner) = None;
}

#[cfg(test)]
mod tests {
    use super::super::drive::tests::{driven, end_battle, in_field};
    use super::super::tests::fresh;
    use super::super::{arm, disarm};
    use super::*;

    fn frame(e: &mut Exec) {
        e.call_cdecl(crate::hidden::ANIMATE, &[]).unwrap();
    }

    fn words(e: &Exec) -> [u32; 3] {
        [BOOSTER_LEVEL.get(&e.mem()), CHEAT_POWERUP.get(&e.mem()), PAUSE_REQUEST.get(&e.mem())]
    }

    fn press_everything(e: &Exec) {
        BOOSTER_LEVEL.set(&mut e.mem(), 2);
        CHEAT_POWERUP.set(&mut e.mem(), 1);
        PAUSE_REQUEST.set(&mut e.mem(), 1);
    }

    #[test]
    fn a_shared_battle_runs_at_its_own_speed_and_never_pauses() {
        let _one = fresh();
        let mut e = in_field();
        crate::media::set_requested_speed(4.0);
        crate::media::apply_speed(&e.shared().clock);
        press_everything(&e);
        enforce(true);
        assert!(arm(0));
        frame(&mut e);
        assert_eq!((enforced(), words(&e)), (false, [2, 1, 1]), "armed only: the player's own game");
        assert!((e.shared().clock.speed() - 4.0).abs() < 1e-9);
        driven(&mut e);
        frame(&mut e);
        assert_eq!((enforced(), words(&e)), (true, [0, 0, 0]));
        assert!((e.shared().clock.speed() - 1.0).abs() < 1e-9);
        // asked for meanwhile: kept for later
        press_everything(&e);
        assert!((crate::media::set_requested_speed(8.0) - 1.0).abs() < 1e-9);
        frame(&mut e);
        assert_eq!(words(&e), [0, 0, 0]);
        end_battle(&mut e);
        frame(&mut e);
        assert_eq!((enforced(), words(&e)), (false, [2, 1, 0]), "what the player had before the battle");
        assert!((e.shared().clock.speed() - 8.0).abs() < 1e-9);
        // a pause that is open already is the game's to close
        driven(&mut e);
        PAUSE_ENTERED.set(&mut e.mem(), 1);
        PAUSE_REQUEST.set(&mut e.mem(), 1);
        frame(&mut e);
        assert_eq!(words(&e), [0, 0, 1]);
        // a disarm is enough to let go of everything
        disarm();
        frame(&mut e);
        assert_eq!((enforced(), words(&e)), (false, [2, 1, 1]));
        crate::media::set_requested_speed(1.0);
    }

    #[test]
    fn without_the_switch_a_driven_battle_changes_nothing() {
        let _one = fresh();
        let mut e = in_field();
        assert!(arm(0));
        driven(&mut e);
        press_everything(&e);
        frame(&mut e);
        assert_eq!((enforced(), words(&e)), (false, [2, 1, 1]));
    }
}
