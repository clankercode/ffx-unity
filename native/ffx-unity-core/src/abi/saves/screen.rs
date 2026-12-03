//! Intercept the native save screen only after the game has reserved it.
use std::sync::atomic::{AtomicBool, AtomicI32, Ordering};

use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

use super::call;

const SCREEN_STATE: u32 = 0x00cc_b994;
const IS_SAVE: u32 = 0x00cc_b99c;
static OWNED: AtomicBool = AtomicBool::new(false);
static OPEN: AtomicI32 = AtomicI32::new(0);
pub(super) const LOAD: i32 = 1;
pub(super) const SAVE: i32 = 2;

pub(super) fn register(table: &mut Table) {
    assert!(table.chain(0x0081_ff80, Link::Rust(handle)));
}

pub(super) fn enable(on: bool) {
    OWNED.store(on, Ordering::Release);
}

pub(super) fn current() -> i32 {
    OPEN.load(Ordering::Acquire)
}

fn handle(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    let state: u32 = exec.mem().read(SCREEN_STATE);
    if state == 1 && (current() != 0 || OWNED.load(Ordering::Acquire)) {
        if current() == 0 {
            let is_save = exec.mem().read::<u32>(IS_SAVE) == 1;
            if is_save && !matches!(call(exec, 0x0064_80e0, &[]), Ok(1)) {
                return next.call(exec, args);
            }
            OPEN.store(if is_save { SAVE } else { LOAD }, Ordering::Release);
        }
        // Leaving state 1 stops field/script advancement through the stock
        // Sg_MainLoop gate, without asking the Flash save machine to run.
        return Ret::eax(0);
    }
    OPEN.store(0, Ordering::Release);
    next.call(exec, args)
}

pub(super) fn close(exec: &mut Exec) -> Result<(), String> {
    if current() == 0 || exec.mem().read::<u32>(SCREEN_STATE) != 1 {
        return Err("The save screen is no longer open.".into());
    }
    call(exec, 0x008b_3db0, &[])?; // TkMenuCloseSaveLoadScreen
    // Let the game's normal state 3/4 teardown clear the wait and force place.
    call(exec, 0x0064_86e0, &[3])?;
    OPEN.store(0, Ordering::Release);
    Ok(())
}
