# `ffx-rust-float-calls.patch`: float calls of any width, maths intrinsics that never stop

Carried since lane B265 (anima-crash, 2026-12-13). Applies to the pinned `0bdfabe`.

## The stop

The owner's build 150 stopped in Seymour's battle (map 80 `mcyt06`, event `mc/mcyt0600`) as Anima's
overdrive played:

    unported address 0x030003fc (MSVCR110.dll!_CIcos, an import) called from op_rot_point_007ea9d0
    <- op_circle_cross_007e6e50 <- op_segment_circle_cross_007e8fd0 <- opus_camera_limit
    <- opu_camera <- opu_main_host <- magic_0154.dll+0x1110 <- MsEffectProcess <- ...

The `_CIcos` lookup didn't miss. `crt_trig` reads the import slot `0x00b0c3b4`, which holds the stub
`0x030003fc`, and `Exec::call_x87` finds that stub in `x87_imports`. The Rust `_CIcos` ran, but its
operand was a NaN. `sin_cos` returns `None` for a NaN or an infinity: the DLL's x87 path and error
handler (errno, `_matherr`) take those. Without Unicorn the DLL is never mapped, so the `None` fell
through to `x87_call`, which stops the thread at the stub.

The NaN came from one level up. `op_circle_cross_007e6e50` (`ffx-hook` `ported/map.rs`) calls
`rcAngle2D(x1, y1, x2, y2)` through `FArgs::Stack` with **four** words. The map module's `call_float`
routed at most three stack words. A wider call logged `map: no float call of 4 words` and returned
`f64::NAN`, so every `op_circle_cross` turned its points by a NaN angle. The game uses it in the
battle camera's limit (`opus_camera_limit`). An effect that moves the camera past the battle's
limit circle (Anima's overdrive) calls it, then `op_rot_point`, then `_CIcos(NaN)`, and the game
stops.

## The fix, for the whole class

1. **Float calls of any width** (`ported/map.rs` `call_float`, `ported/system.rs` `fcall`,
   `ported/chara.rs` `st0_cdecl`): a cdecl function returning in `ST0` with more stack words than
   the explicit match arms now goes through `call_cdecl_f64` (up to 12 words, cdecl, so the extra
   zero words are harmless) instead of becoming a NaN. A census of the three helpers that ended in
   `f64::NAN`/`f32::NAN`:
   - `map.rs` `call_float`: `Stack` of 4 or more words. Reached by `op_circle_cross` (4 words, the
     stop) and, through the same `F` closure, by every `ffx-field` bridge that takes `map.rs`'s
     `call_float`. `guide_update.rs`'s 6-word `rcbgSetProjectionMatrixSub` was already routed
     before `call_float` by its own shim.
   - `system.rs` `fcall`: 7 or more words.
   - `chara.rs` `st0_cdecl`: 0 or 4 or more words.

   `chara.rs` `ci_call` (an `_CI*` of other than one or two operands) still returns NaN. No
   intrinsic takes three operands, so that arm can't be reached.
2. **The maths intrinsics without the DLL** (`ffx-host` `crt_math.rs`): every `_CI*` x87 intrinsic
   (`intrinsic`) and every `_libm_sse2_*_precise` function (`sse_function`, `sse2_function`) keeps
   its bit-exact port first. The cases it hands to the DLL are NaN or infinite operands, domain
   errors (`acos(2)`, `log(-1)`), overflow, another control word and an unknown `MSVCR110.dll`
   build. With no DLL mapped, these now get the IEEE result instead of a hard stop:
   - a NaN operand comes back quieted;
   - a domain error gives the indefinite NaN (`0xfff8…`);
   - otherwise the result is Rust's `f64` function's.

   These are the values the DLL's handler leaves in `ST0`/`xmm0` once `errno` is set; the game reads
   neither `errno` nor `_matherr`. The SSE2 functions already did this for NaN and infinite operands
   without the DLL (`non_finite`, upstream); the intrinsics now follow the same rule.
   So that a fallback can't hide a bug elsewhere (a NaN from a call that went wrong, as here), the
   first fallback of each import in a process logs one line, to stderr (the player's log) and the
   host's notes (the "game thread ended" report): `ffx-host: crt_math: _CIcos without MSVCR110.dll:
   a case the exact port hands on (...) took the IEEE result (first time; later ones are not
   logged)`. Later ones of the same import are silent (an atomic bit mask, no lock). With the DLL mapped (Unicorn builds), nothing changes: `None`
   still runs the export. This covers all 13 `_CI*` imports of `FFX.exe` (`acos`, `asin`, `atan`,
   `atan2`, `cos`, `cosh`, `fmod`, `pow`, `sin`, `sinh`, `sqrt`, `tan`, `tanh`) and its 11
   `_libm_sse2_*_precise` imports, so no port that reaches a C runtime maths routine through an
   import slot (`crt_trig`, `crt_tan`, `crt_atan2`, `st0_call`, `ci_call`, `call_sse`, ...) can stop
   at a stub again.

## Tests

`native/ffx-unity-core/tests/float_calls.rs` (FFXU, game-gated) boots `FFX.exe` with ffx-host's own
table, as the player does:

- `op_circle_cross_turns_by_rc_angle_2d_without_a_stop`: the owner's chain on two lines (crossings
  (±4, 3); a slanted line whose points lie on the line and the circle). Without the patch it stops at
  `0x030003fc` (`MSVCR110.dll!_CIcos`).
- `op_segment_circle_cross_runs_without_a_stop`: the owner's caller.
- `every_x87_intrinsic_answers_every_operand_without_the_dll`: every `_CI*` import, through its
  slot, on NaN, ±∞, ±2, 0, 1e300 and a denormal (both operands for the binary ones). None stops,
  and a NaN in gives a NaN out.

## Upstream

Proposed for ffx-rust as two changes: the helpers' width (`ffx-hook`), and the IEEE fallback
without the DLL (`ffx-host`). Drop the carried patch once the pinned revision has both.
`float_calls.rs` keeps guarding the behaviour after the bump.
