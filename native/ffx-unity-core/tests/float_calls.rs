// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane B265 (anima-crash): ported code that reaches a C runtime maths intrinsic must never stop the
//! game without Unicorn.
//!
//! The owner's stop (build 150, Seymour's battle in mcyt06, Anima's overdrive): `opus_camera_limit`
//! -> `op_segment_circle_cross` -> `op_circle_cross_007e6e50` -> `op_rot_point_007ea9d0` ->
//! `_CIcos` at its import stub `0x030003fc`. `op_circle_cross`'s shim sent `rcAngle2D`'s four stack
//! words to a float-call helper that routed at most three and returned NaN; `_CIcos(NaN)` has no
//! exact Rust side (the DLL's handler takes it), and without the DLL that meant the stub's hard stop.
//!
//! Needs `FFX_GAME_DIR` (the image and `MSVCR110.dll`'s constants); skips without it. Boots the
//! image with ffx-host's own table, as the player does, and calls the ported functions from Rust.

use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Stop};

/// `op_circle_cross_007e6e50(x0, y0, r, x1, y1, x2, y2, xs, ys)`: the crossings of the line through
/// `(x1, y1)` and `(x2, y2)` with the circle of radius `r` about `(x0, y0)`.
const OP_CIRCLE_CROSS: u32 = 0x007e_6e50;
/// `op_segment_circle_cross_007e8fd0(x0, y0, r, x1, y1, x2, y2, out, out2)`, its caller.
const OP_SEGMENT_CIRCLE_CROSS: u32 = 0x007e_8fd0;

fn boot(test: &str) -> Option<Exec> {
    let dir = ffx_import::test_support::game_dir(test)?;
    let exec = ffx_host::boot(&dir.join("FFX.exe")).expect("boot FFX.exe");
    // the player's build: no C runtime DLL in the arena (no Unicorn)
    assert!(exec.shared().dlls.is_empty(), "this build maps the C runtime DLLs");
    Some(exec)
}

fn f(v: f32) -> u32 {
    v.to_bits()
}

fn stop_text(exec: &Exec) -> String {
    match exec.stopped() {
        Some(Stop::Failed(why, at)) => format!("stopped at {at:#010x}: {why}"),
        other => format!("{other:?}"),
    }
}

/// The owner's chain: `op_circle_cross` gets `rcAngle2D`'s angle (four stack words) and turns the
/// centre by it with `op_rot_point` (`_CIcos`/`_CIsin`). Before the fix the angle was NaN and the
/// game stopped at `_CIcos`'s import stub.
#[test]
fn op_circle_cross_turns_by_rc_angle_2d_without_a_stop() {
    let Some(mut exec) = boot("float_calls::op_circle_cross") else { return };
    let out = exec.alloc(16);
    let (xs, ys) = (out, out + 8);
    // the circle r = 5 about the origin, the line y = 3 from (-10, 3) to (10, 3): crossings (±4, 3)
    let args = [f(0.0), f(0.0), f(5.0), f(-10.0), f(3.0), f(10.0), f(3.0), xs, ys];
    let n = exec.call_cdecl(OP_CIRCLE_CROSS, &args);
    assert!(exec.stopped().is_none(), "{}", stop_text(&exec));
    assert_eq!(n.expect("op_circle_cross returned"), 2);
    let mem = exec.mem();
    let mut pts: Vec<(f32, f32)> =
        (0..2).map(|i| (mem.read::<f32>(xs + 4 * i), mem.read::<f32>(ys + 4 * i))).collect();
    pts.sort_by(|a, b| a.0.total_cmp(&b.0));
    for ((x, y), (wx, wy)) in pts.iter().zip([(-4.0f32, 3.0f32), (4.0, 3.0)]) {
        assert!((x - wx).abs() < 1e-4 && (y - wy).abs() < 1e-4, "crossings {pts:?}");
    }
    // a slanted line, so the angle is not 0 (rcAngle2D's atan path) and the turn uses cos and sin
    let args = [f(1.0), f(2.0), f(3.0), f(-5.0), f(-4.0), f(5.0), f(6.0), xs, ys];
    let n = exec.call_cdecl(OP_CIRCLE_CROSS, &args).expect("op_circle_cross returned");
    assert!(exec.stopped().is_none(), "{}", stop_text(&exec));
    // the line y = x + 1 through the circle about (1, 2): distance |1 - 2 + 1| / √2 = 0 < 3
    assert_eq!(n, 2);
    let mem = exec.mem();
    for i in 0..2 {
        let (x, y) = (mem.read::<f32>(xs + 4 * i), mem.read::<f32>(ys + 4 * i));
        assert!((y - (x + 1.0)).abs() < 1e-3, "point {i} ({x}, {y}) is off the line");
        let d = ((x - 1.0).powi(2) + (y - 2.0).powi(2)).sqrt();
        assert!((d - 3.0).abs() < 1e-3, "point {i} ({x}, {y}) is {d} from the centre");
    }
}

/// The owner's caller, `op_segment_circle_cross`, over the same segment.
#[test]
fn op_segment_circle_cross_runs_without_a_stop() {
    let Some(mut exec) = boot("float_calls::op_segment_circle_cross") else { return };
    let out = exec.alloc(32);
    let args = [f(0.0), f(0.0), f(5.0), f(-10.0), f(3.0), f(10.0), f(3.0), out, out + 16];
    let r = exec.call_cdecl(OP_SEGMENT_CIRCLE_CROSS, &args);
    assert!(exec.stopped().is_none(), "{}", stop_text(&exec));
    assert!(r.is_ok());
}

/// Every `_CI*` intrinsic `FFX.exe` imports, called through its import slot (as `crt_trig` and the
/// map's `st0_call` do) with operands the exact ports hand to the DLL: NaN, ±∞, out of domain.
/// Without the DLL none may stop the game; each gives the IEEE result (a NaN operand quieted, a
/// domain error the indefinite NaN).
#[test]
fn every_x87_intrinsic_answers_every_operand_without_the_dll() {
    let Some(mut exec) = boot("float_calls::x87_intrinsics") else { return };
    use ffx_bridge::route::{Float, Router as _};
    let slots: Vec<(String, u32)> = exec
        .shared()
        .image()
        .imports
        .iter()
        .filter(|i| i.dll.eq_ignore_ascii_case("MSVCR110.dll") && i.name.starts_with("_CI"))
        .map(|i| (i.name.clone(), i.slot))
        .collect();
    let mut checked = 0;
    for (name, slot) in slots {
        let op = name.trim_start_matches("_CI");
        let target: u32 = exec.mem().read(slot);
        let two = matches!(op, "pow" | "atan2" | "fmod");
        let odd = [f64::NAN, f64::INFINITY, f64::NEG_INFINITY, 2.0, -2.0, 0.0, 1e300, -1e-310];
        for &a in &odd {
            let seconds: &[f64] = if two { &odd } else { &[0.0] };
            for &b in seconds {
                let st: Vec<f64> = if two { vec![a, b] } else { vec![a] };
                // a stop unwinds the routed call (`Halted`): catch it and report the stop
                let r = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
                    exec.call_x87(target, &st, Float::F64)
                }));
                assert!(
                    r.is_ok() && exec.stopped().is_none(),
                    "_CI{op}{st:?} stopped the game: {}",
                    stop_text(&exec)
                );
                let v = r.unwrap();
                // a NaN operand gives a NaN; a finite in-domain one a finite or infinite value
                if st.iter().any(|x| x.is_nan()) && op != "pow" {
                    assert!(v.is_nan(), "_CI{op}{st:?} = {v}");
                }
                checked += 1;
            }
        }
    }
    assert!(checked > 0, "no _CI* imports found");
    // the first fallback of an import is logged once (a fallback must not hide a NaN from a call
    // that went wrong, as the owner's did): `_CIcos(NaN)` took it above
    let notes = ffx_host::log::notes();
    let cos = notes.iter().filter(|n| n.starts_with("crt_math: _CIcos without MSVCR110.dll")).count();
    assert_eq!(cos, 1, "the _CIcos fallback note, once: {notes:?}");
}

/// The `_libm_sse2_*_precise` functions `FFX.exe` imports, called as the ported code calls them
/// (`Exec::call_sse`, `call_sse2` for `pow`) with the operands the exact ports hand on. Without the
/// DLL none may stop the game; a NaN operand gives a NaN.
#[test]
fn every_sse2_function_answers_every_operand_without_the_dll() {
    let Some(mut exec) = boot("float_calls::sse2_functions") else { return };
    let slots: Vec<(String, u32)> = exec
        .shared()
        .image()
        .imports
        .iter()
        .filter(|i| i.dll.eq_ignore_ascii_case("MSVCR110.dll") && i.name.starts_with("_libm_sse2_"))
        .map(|i| (i.name.clone(), i.slot))
        .collect();
    let odd = [f64::NAN, f64::INFINITY, f64::NEG_INFINITY, 2.0, -2.0, 0.0, -0.0, 1e300, -1e-310];
    let mut checked = 0;
    for (name, slot) in slots {
        let target: u32 = exec.mem().read(slot);
        let two = name.contains("_pow_");
        for &a in &odd {
            let seconds: &[f64] = if two { &odd } else { &[0.0] };
            for &b in seconds {
                let r = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
                    if two { exec.call_sse2(target, a, b) } else { exec.call_sse(target, a) }
                }));
                assert!(
                    r.is_ok() && exec.stopped().is_none(),
                    "{name}({a}, {b}) stopped the game: {}",
                    stop_text(&exec)
                );
                let v = r.unwrap();
                // pow(x, 0) = 1 and pow(1, y) = 1 even for a NaN
                let nan_in = if two { (a.is_nan() && b != 0.0) || (b.is_nan() && a != 1.0) } else { a.is_nan() };
                if nan_in {
                    assert!(v.is_nan(), "{name}({a}, {b}) = {v}");
                }
                checked += 1;
            }
        }
    }
    assert!(checked > 0, "no _libm_sse2_* imports found");
}
