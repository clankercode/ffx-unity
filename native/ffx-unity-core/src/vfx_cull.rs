// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane B110 (`kilika-road`): bypasses the game's field-effect camera-frustum
//! cull (`pppCheckViewCylinder`, `0x00728f10`) while an FFXU camera mode
//! (Third person, First person or Free) is drawing.
//!
//! `pppFpLoop` (`0x00729ab0`) calls `pppCheckViewCylinder(camera, run + 0x40,
//! far, radius, height)` for every room field program (`entry + 0x44 == 0`)
//! and skips running and drawing the effect when it returns non-zero (outside
//! the game's fixed camera frustum). In Game camera mode this hook is off and
//! passes straight through so the game's own visibility test runs untouched.
//! While an own camera draws, `CameraModes` enables the bypass so room fires
//! and other field effects outside the game camera's view stay alive in our
//! camera's view.

use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};

use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `pppCheckViewCylinder(m, v, far, radius, height)` (`0x00728f10`, cdecl) ->
/// 0 when inside the game camera's frustum (or `far < 0`), non-zero when culled.
pub const PPP_CHECK_VIEW_CYLINDER: u32 = 0x0072_8f10;

static BYPASS: AtomicBool = AtomicBool::new(false);
static BYPASSED: AtomicU64 = AtomicU64::new(0);

/// Chains the field-effect visibility hook before boot (starts off for Game camera).
pub fn register(table: &mut Table) {
    reset();
    assert!(table.chain(PPP_CHECK_VIEW_CYLINDER, Link::Rust(check_view_cylinder)));
}

/// Turns the field-effect camera-frustum cull bypass on (own cameras) or off (Game camera).
pub fn set_bypass(on: bool) {
    BYPASS.store(on, Ordering::Relaxed);
}

/// Whether the field-effect cull bypass is currently active.
#[cfg(test)]
#[must_use]
pub fn bypass() -> bool {
    BYPASS.load(Ordering::Relaxed)
}

/// How many `pppCheckViewCylinder` tests were bypassed since boot (diagnostics).
#[must_use]
pub fn bypassed() -> u64 {
    BYPASSED.load(Ordering::Relaxed)
}

/// Resets the bypass state and diagnostic counter on boot or stop.
pub fn reset() {
    BYPASS.store(false, Ordering::Relaxed);
    BYPASSED.store(0, Ordering::Relaxed);
}

fn check_view_cylinder(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if BYPASS.load(Ordering::Relaxed) && e.is_main() {
        BYPASSED.fetch_add(1, Ordering::Relaxed);
        return Ret::eax(0);
    }
    next.call(e, args)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn the_hook_chains_onto_ported_ppp_check_view_cylinder() {
        let mut table = ffx_host::ports::table();
        assert!(
            table.get(PPP_CHECK_VIEW_CYLINDER).is_some(),
            "ffx-host ports pppCheckViewCylinder ({PPP_CHECK_VIEW_CYLINDER:#x})"
        );
        register(&mut table);
        let entry = table
            .get(PPP_CHECK_VIEW_CYLINDER)
            .expect("still registered");
        assert!(
            matches!(entry.port, ffx_host::table::Port::Chain(_)),
            "pppCheckViewCylinder is a hook chain now"
        );
        assert!(!bypass(), "starts off so Game camera keeps exact culling");
        assert_eq!(bypassed(), 0);
        set_bypass(true);
        assert!(bypass());
        reset();
        assert!(!bypass());
    }
}
