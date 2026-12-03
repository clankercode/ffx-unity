//! Development diagnostics configured before the host starts.

use std::sync::atomic::{AtomicBool, Ordering::Relaxed};

static ATEL_STALL: AtomicBool = AtomicBool::new(false);

/// Enables Atel wait diagnostics for the next boot. Development players only.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_enable_atel_stall_check() {
    ATEL_STALL.store(true, Relaxed);
}

pub(crate) fn atel_stall_enabled() -> bool {
    ATEL_STALL.swap(false, Relaxed)
}
