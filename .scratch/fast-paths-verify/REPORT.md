ready 7a8ad094

# B205 fast-paths-verify

B195's five unreached `calc_element` branches are now reached and compared byte for byte with the game's function:
- 0 mismatches across the planted branches;
- 0 mismatches across a 25-area live census.

One real fault was fixed: a failed mid-run game call used to report the call handled. It now gives back every
byte and falls back to the game's function. No mismatch turned up anywhere, so no other byte-for-byte fix was needed.

## Per-branch table (calls, mismatches)

### Branches no developer save reaches

Developer saves never reached these branches, either in B195 or in this lane's 25-area census (all 0 there). So
`FFXU_FAST_VERIFY=plant` forces them onto live characters in a booted game.

How a planted call works:
- the rare input word is set on a real character;
- the fast path runs, then the game's function (`next`) runs on the same input;
- every byte either may write is diffed;
- then the spans and the planted words are put back, and the real call runs as the game's.

The test is `native/ffx-unity-core/tests/fast_paths_planted.rs`. It runs devsave 41 for 500 updates, devsave 7
for 60, then battle 6 for 600. The numbers below are from the run on the final code (b2337068,
`review/planted.log`); the lane's run before the review had 3660 planted calls, also 0 mismatches.

| branch (planted input) | calls | mismatches |
|---|---|---|
| `given_world` (chr+0x10c world matrix given) | 296 | 0 |
| `given` (element +0xc8 matrix given, uploads) | 461 | 0 |
| `given` + skip upload (NO_SKELETON_UPLOAD) | 333 | 0 |
| `quat`, weight 1 (+0xcc, +0xe0 = 1) | 333 | 0 |
| `quat`, weight 0.375 | 333 | 0 |
| `quat`, weight 0 | 333 | 0 |
| `quat` + skip upload | 333 | 0 |
| `restore_66` (id 0x66, restore flag) | 242 | 0 |
| `restore_66` on a held bone | 27 | 0 |
| `id_206a` (model 0x206a) | 239 | 0 |
| `id_206a` with a kept bone (>= 0x42, not uploaded) | 208 | 0 |
| failed `Ch_ElemCalcQuaternion` call → refuse + no byte changed | 517 | 0 |
| failed model-0x66 restore call → refuse + no byte changed | 241 | 0 |
| **total planted** | **3661** (99,288,064 bytes compared) | **0** |

### Branches the live runs reach

In the same test run, the natural (unplanted) calls were:
- 14,644 checked, 0 mismatches, 0 fallbacks;
- `parent` 2829, `own_world` 11815;
- `elements`/`angles` 981,956;
- `skip_upload` 205, `uploads` 10,609.

The census below adds 74,943 more checked calls.

## Area census (`tools/fast-paths-census.sh`, 300 updates per area, headless, `FFXU_FAST_VERIFY=1`)

Run on the final code (7a8ad094); logs in `r2/census/`. The first run, at 063f3a63, gave the same result:
74,873 calc and 55,702 bounds calls, 0 mismatches, save 32 stopped, 336 fallbacks on bika.

| save | area | map | updates | calc calls | calc mismatches | fallbacks | bounds calls | bounds mismatches |
|---|---|---|---|---|---|---|---|---|
| 1 | bjyt | 49 | 300 | 2705 | 0 | 0 | 993 | 0 |
| 3 | cdsp | 71 | 301 | 2697 | 0 | 0 | 1661 | 0 |
| 7 | bsil + battle 6 | 70 | 603 | 6479 | 0 | 0 | 3885 | 0 |
| 13 | ptkl | 43 | 300 | 3747 | 0 | 0 | 2317 | 0 |
| 17 | klyt | 65 | 300 | 2288 | 0 | 0 | 2018 | 0 |
| 22 | lchb | 267 | 300 | 337 | 0 | 0 | 6 | 0 |
| 32 | mihn | 95 | stopped* | 29 | 0 | 0 | 15 | 0 |
| 41 | kino | 119 | 300 | 5842 | 0 | 0 | 4661 | 0 |
| 46 | djyt | 82 | 300 | 4039 | 0 | 0 | 3304 | 0 |
| 48 | genk | 235 | 300 | 3394 | 0 | 0 | 3007 | 0 |
| 50 | guad | 243 | 302 | 2718 | 0 | 0 | 1992 | 0 |
| 51 | kami | 140 | 302 | 3399 | 0 | 0 | 2670 | 0 |
| 54 | mcfr | 110 | 300 | 2383 | 0 | 0 | 1999 | 0 |
| 56 | maca | 215 | 300 | 4044 | 0 | 0 | 2980 | 0 |
| 57 | mcyt | 106 | 300 | 5033 | 0 | 0 | 4966 | 0 |
| 62 | bika | 129 | 301 | 2401 | 0 | 333 | 1346 | 0 |
| 66 | azit | 280 | 300 | 2379 | 0 | 1 | 1654 | 0 |
| 67 | hiku | 194 | 301 | 3056 | 0 | 0 | 2662 | 0 |
| 71 | bvyt | 182 | 301 | 679 | 0 | 0 | 339 | 0 |
| 76 | stbv | 209 | 300 | 2699 | 0 | 0 | 1324 | 0 |
| 82 | nagi | 223 | 300 | 6442 | 0 | 0 | 5302 | 0 |
| 90 | mtgz | 259 | 300 | 4751 | 0 | 0 | 4285 | 0 |
| 95 | zkrn | 363 | 301 | 694 | 0 | 0 | 346 | 0 |
| 97 | dome | 222 | 300 | 2012 | 0 | 0 | 1636 | 0 |
| 108 | sins | 322 | 302 | 696 | 0 | 0 | 339 | 0 |
| **total** | **25 areas** | | | **74,943** | **0** | **334** | **55,707** | **0** |

Notes on the census:
- The full table, with every branch column, is in `.scratch/fast-paths-verify/census.md`.
- *Save 32: the headless host stopped on an unported import:
  - `MSVCR110.dll!_CIatan`, called from `MsMoveChr` <- `MsBattleProcess`.
  - It is not a fast-path fault. Save 15 stops the same way, so the default list uses 17 for Kilika.
  - The script records the stop as a row and goes on in a new process.
- Fallbacks (bika 333, azit 1): the fast path refused these calls, and the game's function ran on its own. The
  verify confirms that a refusal changed no byte.
- To run the census again: `tools/fast-paths-census.sh [--saves 7:bsil,41:kino] [--updates N] [--out DIR]`.
  - It takes about 9 minutes for 25 areas.
  - It needs no player or GPU.
  - It exits 1 on any mismatch.

## Fixes (file:line)

1. **A failed call part way through now falls back.** At a2eb2872, `calc_element.rs:874` and `:920` returned
   `true` ("handled") after a failed `Ch_ElemCalcQuaternion` or model-0x66 restore call, which had already written
   part of the output. The fix:
   - `try_calc_element` now returns `Fast::{Done, Refused}` (`native/ffx-unity-core/src/calc_element.rs:528`).
   - `calls_mid_run` (`:539`) names the characters whose run makes a game call part way. It checks flags gathered by the validation pass, so ordinary characters pay no extra pass.
   - For those characters only, a `Spans` guard is saved before writing (`:720`).
   - A failed call returns `give_back` (`:553`, used at `:943` and `:989`). It restores every byte and returns
     `Refused`.
   - The hook then runs the game's function (`:130`).
   - Tests:
     - `calls_mid_run_names_the_characters_that_need_a_guard` (`:1449`);
     - `a_failed_mid_run_call_restores_and_refuses` (`:1464`);
     - live: `fail_quat` 517 and `fail_restore` 241 planted failures, all refused with 0 bytes changed.
2. **The self-test's initial boot wait went from 60 s to 120 s.** The change is
   `CutsceneSmoothSelfTest.InitialBootSeconds = SelfTestProgress.BootStallSeconds`
   (`unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/CutsceneSmoothSelfTest.cs:83`, used at `:285`). Its test is
   `CutsceneSmoothTests.TheSelfTestsInitialBootWaitsTwoMinutes` (`Tests/EditMode/CutsceneSmoothTests.cs:29`).
3. **Plant mode (tests only).** `FFXU_FAST_VERIFY=plant` is read in `native/ffx-unity-core/src/fast_verify.rs:31`
   and handled in `calc_element::plant` (`calc_element.rs:1004`).
   - It holds one lock across each verify call, so a planted input is never seen by another character's call.
   - Its line, `calc_element_planted`, is added to `ffxu_fast_paths_verify` (`src/abi/diagnostics.rs:248`).
   - `Stats` now holds 16 branch slots.
4. **The census.** The script is `tools/fast-paths-census.sh` and its test is `tests/fast_paths_census.rs`. The
   shared boot helpers are in `tests/fast_paths_common/mod.rs`.
   - `tools/native.sh test` now passes extra cargo arguments through.
   - `--out` may be a relative path (the script makes it absolute; 7a8ad094).
   - The docs are in `docs/dev-tools.md`, in the Cutscene smoothness section.

## Checks

All on the final code (9263dae6, which is b2337068 plus REVIEW.md; 7a8ad094 then changed only the census script),
after the review's fixes:
- `tools/native.sh clippy`: clean.
- `tools/native.sh build linux` + `install-unity linux`: OK (plug-in built at 9263dae6).
- `tools/native.sh test`: 503 passed, 0 failed, 3 ignored over 17 test binaries. The game-gated tests ran with the
  game (0 skipped), including `fast_paths_planted` and `fast_paths_verify`.
- `tools/unity.sh check`: FFXU compile ok, and `tools/unity.sh test EditMode "Cutscene|FastPath|Skeleton|Anim"`:
  68 total, 68 passed, 0 failed, 0 skipped. Both ran at 063f3a63; the review changed no C#, and the player build
  below compiled all of it again on the final code.
- `tools/unity.sh build linux64`: Succeeded (0 errors).
- `tools/xleft.sh sweep 7 15 27`:
  - 3/3 PASS;
  - 3/3 exact checkpoint matches;
  - mean RGB 9.206 / 6.888 / 6.681 (median 6.888, worst 9.206 of 255).
- `tools/fast-paths-census.sh` (7a8ad094, which only lets `--out` be relative): PASS, 25 areas, 74,943 calc_element
  and 55,707 updateBoundsFromSkeleton calls, 0 mismatches, 1 host stop (save 32, `_CIatan`).
- `python3 -I tools/check-privacy.py`: clean before every commit.

## kino02 ×2 (x-left, `--exclusive`, Remastered, 60 fps cap)

The setup:
- Devsave 41, the crusade gathering (`/map/kino/kino02/`, story 835).
- `--selftest-cutscene-smooth` with plan `41@2@60@8`.
- Fast paths on (the default).

| run | host updates/s | ticks/upd | update_ms mean/p95/max | work mean/p95/p99 (ms) | render mean/p95/p99 | GPU mean/p95/p99 | result |
|---|---|---|---|---|---|---|---|
| 1 (`20261210-120340-3300307`) | **59.6** | 1.00 | 7.5 / 8.5 / 17.8 | 6.18 / 7.03 / 8.48 | 1.18 / 1.49 / 1.71 | 4.03 / 4.68 / 5.57 | PASS |
| 2 (`20261210-120412-3309345`) | **60.2** | 1.00 | 7.3 / 8.2 / 8.9 | 5.81 / 6.62 / 7.37 | 1.22 / 1.46 / 1.85 | 4.13 / 5.28 / 5.37 | PASS |

- Both runs are on the final code and at or above 55 updates/s; B195 measured 59.0.
- Before the review (063f3a63), the same runs gave 59.5 and 60.1.
- "Work" is main-thread work minus the present and target-fps waits.
- log-scan found 0 exceptions in both runs.

## Review

An Opus-high review (`.scratch/fast-paths-verify/REVIEW.md`) found the lane correct and said **land**. It made
three fixes in b2337068, all in `calc_element.rs`:
- **F1, hot-path cost.** `calls_mid_run` walked every element a second time on every ordinary call. The validation
  loop now notes any quaternion element as it goes, so `calls_mid_run` (`:539`) only checks flags.
- **F2, restore-flag race.** The model-0x66 `RESTORE_66` flag was read twice. If it changed between the two reads, a
  restore call could fail with no guard. It is now read once (`:620`), and the guard and the call share the value.
- **F3, a possibly hollow check.** A new `id_206a_kept` sub-count shows that the kept-bones path really ran
  (`:1179`). `holds_bone` now checks that every pointer it follows is mapped.
- **F4** corrected two comments.

After the review, native, the player build, kino02 ×2, the sweep and the census were all run again on the final code.

## Owner check

Nothing new to see. This lane proves that B195's cutscene speed-up is exact and adds a safety fallback. If you want
to look:
- Play Mushroom Rock Ridge (`kino02`) and a battle at ×2 in Remastered.
- Cutscenes should stay smooth, at about 60 updates/s.
- Battles should play as before.
- Start the player with `--fast-paths-verify` to compare every call live. Its log should show
  `ffxu fast-verify: ... mismatches 0`.

## Leftovers

The lane folder keeps the logs: census, planted, kino02 ×2, sweep. The recheck after the review is in `r2/`. Both boxes' run folders are cleaned.
