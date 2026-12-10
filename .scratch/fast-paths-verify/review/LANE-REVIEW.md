# B205 fast-paths-verify: review

Verdict: **land** (review fixes committed at b2337068). The lane should only refresh the line numbers in its REPORT.md
(see "For the lane" below).

Reviewed `git diff a2eb2872..HEAD` (883eb3f5, a8376056; 063f3a63 was seen but is the lane's own census work, left
alone at its request). Read against upstream `ffx-chara/src/parts.rs` `ch_calc_element` (:1229) and
`ch_elem_calc_quaternion` (:816), and `ffx-graphic/src/state.rs` `character_set_skeleton_matrices` (:437) and
`character_restore_skeleton_matrix` (:474).

## What holds (checked, no change needed)

- **The guard covers every byte written before a failing call.**
  - The fast path writes these character words: `+0x15c` (pitch), `+0x1d0`, `+0x210` and `+0x250`. All of them sit
    inside `chr+0x150..+0x290`, which is a verify span.
  - It writes these element words: `+0x88..+0xc8`, the `+0xc8` zeroing, and what `Ch_ElemCalcQuaternion` writes
    (`+0x88` and `+0xb8..+0xc0`, which lies inside the matrix). All of them sit inside the element span
    (`n * 0x160`).
  - It writes uploads to `inst+0xc` outs under both lists. These are verify spans, and pre-validation already
    required them mapped.
  - The quaternion port also writes to its own host `scratch()`, which is not game state.
  - Overlapping spans (for example two meshes sharing an out buffer) restore correctly, because each saved copy holds
    the same original bytes.
  - `give_back` restores to the bytes saved just before step 1, so memory ends exactly as it was. The hook then runs
    `next` on the same input.
- **`Exec::call` fails in practice only when the host halts** (`Error::Stopped`) or the stack overflows. Falling
  back to `next` is therefore safe; `next` sees the same halt.
- **Plant mode's undo order is right.**
  - The spans are saved after planting, so `spans.restore` returns them to the planted state. The undo then reverses
    the planted words in LIFO order.
  - The element's `+0xc8`/`+0xcc`/`+0xe0` sit inside the element span. `chr+0`, `chr+0x10c` and the two globals sit
    outside it. Both kinds come back.
  - Restoring the spans after `next` is right: the real verify call that follows starts from the game's own input.
- **The lock cannot deadlock.**
  - The ported `Ch_CalcElement` (`next`) calls the quaternion, the matrix helpers, `SetSkeletonMatrices` and
    `RestoreDefault`, but never `Ch_CalcElement` again, so the lock is never re-entered.
  - A poisoned lock is recovered.
  - `BLOCK` is allocated under the lock (no double alloc). It is never freed: a one-off 0x100-byte test-mode block.
  - No planted pointer outlives the call.
- **The planted comparisons are not vacuous.**
  - `given_world`, `given` and `quat` are read by both sides.
  - Refusals count as `fallbacks` (0 in the run), not as checks.
  - `fail_*` counts only when the failing call was really reached (the `FAILED` counter), and a `Done` result there
    is recorded as a mismatch.
  - `quat_0` (weight 0) runs the quaternion's early return on both sides, a real branch.
- **The non-verify hot path** builds no `Spans` and allocates nothing for ordinary characters. `mid_run_call` adds
  one TLS read, only on quaternion or restore calls. One extra cost was found and is fixed in F1 below.
- **C# 9 / IL2CPP.** `internal const double InitialBootSeconds = SelfTestProgress.BootStallSeconds` (120.0) is fine,
  and `InternalsVisibleTo("FFXU.Tests.EditMode")` exists.
- **`tools/native.sh`.** `"${@:3}"` is empty for `release.sh`'s bare `tools/native.sh test`.
- **Docs.** `docs/dev-tools.md` and the `ffx_unity_diagnostics.h` comment match the code.

## Findings

| # | file:line (at b2337068) | finding | status |
|---|---|---|---|
| F1 | `native/ffx-unity-core/src/calc_element.rs:539`, `:663` | `calls_mid_run` walked every element a second time on every ordinary non-verify call (two arena reads per element, about 70 elements per character, about 15k calls per 600 updates) to find a quaternion element. This is the hot path B195 made fast. The pre-validation loop already reads each element, so it now sets `any_quat` there (one read per angle element), and `calls_mid_run` is a pure flag check. | fixed b2337068 |
| F2 | `calc_element.rs:621`, `:986` | The `RESTORE_66` global was read twice: once for the guard and again before the restore call. If the flag went from 0 to 1 between the two reads, the restore call could run, and fail, with no guard, which is the bug the lane set out to remove. It is now read once with the other inputs, and the guard and the call use the same value. | fixed b2337068 |
| F3 | `calc_element.rs:1180`, `:1240` | The planted `id_206a` count did not show whether the kept-bones path (`bone >= 0x42` not uploaded) ran. A character with no such bone takes the ordinary upload, which would make the check vacuous. Added the sub-count `id_206a_kept` (a planted 0x206a run whose lists hold a kept bone), like `restore_66_bone`. Live run: 208 of 239. `holds_bone` now also checks `items`, `tables`, `inst`, `skel` and `index` are mapped, because it reads `+0x838` too. | fixed b2337068 |
| F4 | `calc_element.rs:24`, `:229` | The module header still said every fallback happens "before modifying arena memory". It now names the put-back-then-fall-back case. The plant-lock comment now says the lock covers only `Ch_CalcElement` calls. Other job threads can still see a planted `NO_SKELETON_UPLOAD` (`DRAW_DETACHED`, which `Ch_IdShadeCalc`/draw code read) or a planted id for the length of one compare. This only perturbs test mode, never verify `=1` or normal play. | fixed b2337068 (comments) |
| F5 | `calc_element.rs` plant, `restore_66` | Only about 11% of planted `restore_66` runs (27 of 242) hit a mesh that holds bone 0x6b/0x6c. The others compare a no-op restore. The lane counts this honestly as `restore_66_bone`. 27 real restores with 0 mismatches is enough. | note, no change |

## Checks run (by the reviewer, at b2337068's tree)

- `tools/native.sh clippy`: exit 0, no warnings (`-D warnings`, all targets).
- `tools/native.sh test linux --lib -- calc_element`: 6 passed, 0 failed, 483 filtered out.
- `FFX_NO_STEAM=1 tools/native.sh test linux --test fast_paths_planted -- --nocapture`: 1 passed, in 44.7 s, with
  devsave 41 (500 updates) and battle 6 (600 updates).
  - `calc_element_planted`: checked 3661, mismatches 0, fallbacks 0, 99,288,064 bytes.
  - Per variant: `given_world` 296, `given` 461, `given_skip` 333, `quat_1`/`quat_half`/`quat_0`/`quat_skip` 333
    each, `restore_66` 242 (`restore_66_bone` 27), `id_206a` 239 (`id_206a_kept` 208), `fail_quat` 517,
    `fail_restore` 241.
  - Natural `calc_element`: checked 14,644, mismatches 0, fallbacks 0.
- `python3 -I tools/check-privacy.py`: clean.
- Not rerun (no Unity or players for the reviewer): the Unity check, EditMode, kino02 ×2 and the sweep. The C#
  change was read only.

Logs: `.scratch/fast-paths-verify/review/{clippy2,unit2,planted}.log`.

## For the lane

- REPORT.md's `calc_element.rs` line references moved with b2337068:
  - `enum Fast` 528, `calls_mid_run` 539, `give_back` 553, guard 720;
  - `give_back` used at 943 and 989; `plant` module 1004;
  - tests at 1449 and 1464.
- The planted table can add `id_206a_kept`.
- The REPORT's first line is still `ready SHA`.
- `calls_mid_run`'s signature changed to `(chr_id, any_quat, uploads, restore)`. Nothing outside `calc_element.rs`
  uses it.
