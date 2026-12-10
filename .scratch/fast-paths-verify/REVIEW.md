review fast-paths-verify: land
b900eaff

# B205 fast-paths-verify independent review

Reviewed `lane/fast-paths-verify` (`7a8ad094`, REPORT `08937704`, sub-review archived at `review/LANE-REVIEW.md` in `7e582c66`) after merging `ffxu-dev` (`22dd6467`, `b900eaff`).

## Audit summary

- **Byte-exactness against `upstream/ffx-rust`:** Audited `calc_element.rs` line-by-line against `ffx-chara/src/parts.rs` (`ch_calc_element`, `ch_elem_calc_quaternion`), `ffx-graphic/src/state.rs` (`character_set_skeleton_matrices`, `character_restore_skeleton_matrix`), `ffx-ps2/src/vu0.rs`, and `ffx-system/src/math.rs`, plus `skeleton_bounds.rs` against `ffx-prender/src/{h2_more10,h2_more9,misc}.rs`. Every branch (`parent`, `given_world`, `own_world`, `pitch`, `given`, `angles`, `quat`, `skip_upload`, `uploads`, `restore_66`, `id_206a`), float width (`f32`/`f64`/`x87::round_trip`), operation order, and early return matches.
- **Fallback guard (`Fast::{Done, Refused}`, `Spans`):** `verify_spans` (`calc_element.rs:152-188`) covers every byte written before either mid-run call (`chr+0x150..+0x290`, `elems..elems+n*0x160`, and every validated mesh `out` buffer under `chr+0x830`/`+0x838`). `restore_66` is read once (`:620`) and `any_quat` is gathered during the existing pre-validation loop (`:673`), so ordinary characters pay no second element walk, no `Spans` snapshot, and no `mid_run_call` TLS read.
- **Plant mode (`FFXU_FAST_VERIFY=plant`):** Cannot be enabled from any player CLI flag or setting (`GameHost.cs:204` sets only `"1"`). When off, `fast_verify::enabled()` short-circuits in `hook` (`:127`) with a single relaxed atomic load and zero `plant` overhead.
- **Mismatch detection & game-gated skip:** Temporarily flipping 1 bit on `s4[12]` (`calc_element.rs:866`) caused `tools/fast-paths-census.sh --saves 7:bsil --updates 20` to exit `1` (`713/713` mismatches, exact differing byte and span offset logged) and `fast_paths_planted` to fail with exit `101` (`mismatches > 0` on both `calc_element_planted` and natural `calc_element`), then reverted. With `FFX_GAME_DIR=/nonexistent`, both `fast_paths_planted` and `fast_paths_census` exited `0` with `SKIP (no game)` (`native: SKIPPED 1 game-gated test(s)`).

## Findings and fixes

1. **Medium — `tools/fast-paths-census.sh:55-61,88` dropped non-zero exits on a batch ending in a host stop — fixed (`c60904f3`).**
   `[[ "$run" -eq 0 ]] || status=$run` only ran in the `else` branch, so a failure/mismatch in a batch whose last row was `stopped` did not propagate `$run`. Now `$run` is recorded before the `stopped` check, and the Python summary also exits `3` (setting `status=1`) whenever `calc_mismatches + bounds_mismatches > 0` in `census.tsv`. Verified with a synthetic `stopped` + mismatch TSV (exit `3`) and live 1-bit mismatch probe (exit `1`).
2. **Low — `plant::plant_one` (`calc_element.rs:1094-1122`) read/wrote `elems` without checking it was mapped — fixed (`38d29f5d`).**
   On characters with `n > 0` and a null/unmapped `elems` pointer (a real fallback condition seen in the census on `bika`/`azit`), `plant_one` would read/write unmapped arena addresses and emit `bad_access` logs. Added `elems_mapped` plus `skip_addr`/`restore_addr` mapping checks before planting, and added unit tests `plant_elems_mapped_rejects_null_zero_and_unmapped` (`:1516`) and `give_back_restores_uploaded_skeleton_matrices_too` (`:1529`, covering Step 3 upload buffer rollback).
3. **Low — `tests/fast_paths_planted.rs:43-48` did not assert `restore_66_bone > 0` or `id_206a_kept > 0` — fixed (`9b669e01`).**
   The sub-review added `id_206a_kept` alongside `restore_66_bone` so those branches cannot silently degrade into no-op comparisons, but the test did not assert them. Both are now asserted `> 0`.

## Live verify results (`b900eaff`)

- **`fast_paths_planted`** (`ind-review/planted-final.log`, 43.29 s, devsave 41 × 500 + devsave 7 × 60 + battle 6 × 600):
  - `calc_element_planted`: **3,670 checked**, **99,333,728 bytes**, **0 mismatches**, **0 fallbacks** (`given_world` 299, `given` 464, `given_skip` 334, `quat_1` 334, `quat_half` 334, `quat_0` 334, `quat_skip` 334, `restore_66` 243, `restore_66_bone` 26, `id_206a` 246, `id_206a_kept` 214, `fail_quat` 510, `fail_restore` 238).
  - Natural `calc_element`: **14,679 checked**, **401,514,176 bytes**, **0 mismatches**, **0 fallbacks**.
- **`tools/fast-paths-census.sh --saves 7:bsil,32:mihn,41:kino --updates 60`** (`ind-review/census-check.out`): **PASS**, 3 areas, **3,695** `calc_element` calls, **2,651** `updateBoundsFromSkeleton` calls, **0 mismatches**. (Lane's 25-area census at `census.md`: 74,943 + 55,707 calls, 0 mismatches, 1 unrelated `_CIatan` host stop on save 32.)

## Cost table (kino02 ×2, 60 fps cap, Remastered, Vulkan, x-left `--exclusive`)

Plan: `--devsave=41 --selftest-cutscene-smooth=out --cutscene-plan=41@2@60@8:label=kino02-gather-x2`. Main work is main-thread frame time minus waits (`Gfx.WaitForPresentOnGfxThread`/`WaitForTargetFPS`). All 3 runs: PASS, 0 `log-scan` exceptions.

| build / flags | updates/s | host `upd_ms` mean / p95 | main work mean / p95 (ms) | render mean / p95 (ms) | GPU mean / p95 (ms) | GPU & box CPU during run |
|---|---|---|---|---|---|---|
| `ffxu-dev` (`ce13578f` `.so`, `20261210-123308-3894752`) | 60.2 | 7.4 / 8.5 | 5.90 / 6.74 | 1.13 / 1.49 | 3.95 / 4.28 | others 0.8% avg (1.2% max), GPU 14%, shader 800–2020 MHz, mem 100–625 MHz, box CPU 14% avg (17% max) |
| `HEAD` (`b900eaff`, fast on, `20261210-122947-3829077`) | 60.1 | 7.3 / 8.8 | 5.59 / 6.66 | 1.17 / 1.57 | 3.98 / 4.30 | others 0.8% avg (1.2% max), GPU 14%, shader 800–800 MHz, mem 100–625 MHz, box CPU 14% avg (18% max) |
| `HEAD --no-fast-paths` (`20261210-123138-3867837`) | 48.9 | 16.4 / 18.4 | 5.78 / 7.07 | 1.20 / 1.54 | 4.02 / 4.52 | others 0.7% avg (1.2% max), GPU 16%, shader 800–800 MHz, mem 100–625 MHz, box CPU 17% avg (23% max) |

No regression against `ffxu-dev`; fast paths cut host `upd_ms` from `16.4 / 18.4 ms` to `7.3 / 8.8 ms` and lift Mushroom Rock Ridge ×2 from `48.9` to `60.1` updates/s.

## Checks (after fixes, `b900eaff`)

- `tools/native.sh clippy`: clean (`-D warnings`, all targets).
- `tools/native.sh build linux` + `install-unity linux`: OK (built at `b900eaff`, plugin verified via `strings` + `cmp`).
- `tools/native.sh test`: **510 passed, 0 failed, 4 ignored**, `0 skipped` (includes `calc_element` 8/8, `fast_paths_planted`, `fast_paths_verify`, `fast_paths_battle_ab`).
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Cutscene|FastPath|Skeleton|Anim"`: **68/68 passed**, 0 failed, 0 skipped.
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS** (`7: mean=9.224`, `15: mean=6.891`, `27: mean=6.681`; 3/3 exact checkpoint matches; median/worst `6.891 / 9.224`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Owner check

Nothing new to see — this lane proves B195's cutscene fast paths byte-for-byte across all rare branches and adds rollback-then-fallback safety on failed mid-run calls. Optionally play Mushroom Rock Ridge (`kino02`) and a battle at ×2 in Remastered (cutscenes stay at ~60 updates/s, battles unchanged), or pass `--fast-paths-verify` and confirm `ffxu fast-verify: ... mismatches 0` in the log.

## Follow-ups

None.
