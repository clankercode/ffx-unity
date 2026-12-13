ready 63770623a

# B265 anima-crash

## Cause
The `_CIcos` lookup did not miss: the import slot `0x00b0c3b4` points to stub `0x030003fc`, and `call_x87` finds it.
The Rust `_CIcos` ran on a NaN, and `sin_cos` leaves a NaN to the DLL's handler (`None`). The player maps no
MSVCR110.dll, so `x87_call` stopped the thread at the stub. The NaN came from ffx-hook `ported/map.rs`
`call_float`, which routed at most 3 stack words. `op_circle_cross_007e6e50` calls `rcAngle2D` with 4, so it got
`f64::NAN`, and `op_rot_point` then called `_CIcos(NaN)`. Anima's overdrive (`magic_0154`) moves the camera past
the battle's limit circle, which reaches `opus_camera_limit` and then this chain.

## Fix
Carried patch `docs/upstream/ffx-rust-float-calls.patch`, written up in `ffx-rust-float-calls.md` and listed in the README and carried-patches.
1. `map.rs` `call_float`, `system.rs` `fcall` and `chara.rs` `st0_cdecl` pass wider calls to `call_cdecl_f64`
   (up to 12 words) instead of returning NaN.
2. `crt_math.rs`: when no DLL is mapped, every `_CI*` and `_libm_sse2_*_precise` case that was left to the DLL
   gets the IEEE result (NaN quieted, indefinite NaN on a domain error, otherwise Rust's f64). With the DLL
   mapped, nothing changes.

## Census
- The three float-call helpers that ended in NaN are all fixed.
- `ci_call` keeps its unreachable 3-operand arm.
- All 13 `_CI*` and 11 `_libm_sse2_*_precise` imports of FFX.exe are covered.

## Test
`native/ffx-unity-core/tests/float_calls.rs` boots FFX.exe without the DLL and runs 3 tests:
- `op_circle_cross` on the owner's chain;
- `op_segment_circle_cross`;
- every `_CI*` import, through its slot, on NaN, ±inf, ±2, 0, 1e300 and a denormal.

Without the fix 0/3 pass (stop at `0x030003fc`, `test-without-fix.log`); with it 3/3. The full native suite passes
(exit 0) and clippy is clean. `unity.sh check` compiles. No C# was touched.

## Live runs
x-left, developer save 58, `--battle=41,0,0` (Seymour, mcyt06), auto-battle, 60 s windows, player built from
63770623a:
- Remastered ×1: PASS, stamp 20261213-165640-2634669, pictures in `live/rem-x1/`.
- Classic ×1: PASS, stamp 20261213-170038-2735875, pictures in `live/cla-x1/`.
- Remastered ×2: PASS, stamp 20261213-170038-2735873 (no pictures) and 20261213-170749-2916246, pictures in `live/rem-x2/`.
- Classic ×2: PASS, stamp 20261213-170745-2914684, pictures in `live/cla-x2/`.
- Remastered ×8: the party wiped (game over, back to the title), stamp 20261213-170604-2873080, pictures in `live/rem-x8/`.

No run logged a stop, an unported address or "no float call".

## Sweep
`xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches.

## Leftovers
**Anima's overdrive was not reached live.** Auto-battle stays in the guards phase, and the bench's window is capped
at 60 s. In ×8 the party fell before Seymour summoned. So no picture of the overdrive exists. The exact chain is
covered by the native test, which fails without the fix. The owner should play through Anima's overdrive from their
own save in the next build. A longer bench window or a "summon now" developer hook would make this live-checkable.
