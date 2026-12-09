review cutscene-smooth: land with follow-ups
1650ed1b

# Review of lane B195 `cutscene-smooth` (ready ec2d87bd)

Reviewed by an independent Opus reviewer, 2026-12-10. The head was reviewed after merging ffxu-dev (B201 shoopuf-fps, C# only).
Review commits:
- 178af2aa: verify mode and live test
- 4bf08231: player flags
- c41a9a55: merge
- 77b6b88d: battle A/B test
- 1650ed1b: merge

## Exactness of the two Rust replacements

The question was whether each fast path writes exactly what the game's own function writes. I answered it by comparing them live, byte for byte, inside the real game.

Verify mode was added in 178af2aa.
- Set it with `FFXU_FAST_VERIFY=1`, or with the player flag `--fast-paths-verify`. The code is in `native/ffx-unity-core/src/fast_verify.rs`.
- Each call the fast path accepts runs twice:
  1. The fast path runs first. Every span either side may write is saved before it, and its bytes are kept.
  2. The spans are restored, then the game's own function (`next`) runs on the same input.
  3. The two results are compared byte by byte. The game's result is the one that stays.
- Hooks:
  - `skeleton_bounds.rs:95` (Stats `:112`, spans/compare `:120`);
  - `calc_element.rs:125` (Stats `:138`, `verify_spans` `:150`, compare `:226`).
- `ffxu_fast_paths_verify` (`abi/diagnostics.rs:235`) reports the counters.
- A unit test plants a one-bit difference and checks that it is caught and the memory restored (`fast_verify.rs`, `a_planted_difference_is_caught_and_spans_restore`).

The live test is `native/ffx-unity-core/tests/fast_paths_verify.rs`. It needs `FFX_GAME_DIR` and passed in 145 s (`.scratch/review/verify-live-1.log`). It drives:
- developer saves 41 and 42 (Mushroom Rock Ridge: the gathering and the 25-actor command post);
- developer save 44 (the Moonflow);
- developer save 7 (the Besaid beach);
- battle 6 (bsil07_00), run as an auto-battle.

| stage | skeleton_bounds checked | calc_element checked | mismatches |
|---|---|---|---|
| devsave 41 | 13,033 | 15,991 | 0 / 0 |
| devsave 42 | 33,510 | 39,522 | 0 / 0 |
| devsave 44 | 48,360 | 56,320 | 0 / 0 |
| Besaid (7) | 49,568 | 58,333 | 0 / 0 |
| battle 6 | **54,385** | **66,769** | **0 / 0** |

Running totals at the end of the test:
- `skeleton_bounds`:
  - work covered: 4,019,737 joints and 2,559,399 boxes;
  - 0 fallbacks, 0 early outs.
- `calc_element`:
  - 5,386,378 elements and 2,176,635,520 bytes compared;
  - branches taken: parent 8,231, own_world 58,538, pitch 938, skip_upload 537, uploads 54,451;
  - 0 fallbacks.

**Verdict on exactness:**
- Both replacements write byte-for-byte what the game writes, on every call and every branch these runs reached.
- One documented deviation remains, finding (a).
- Five `calc_element` branches were never reached, finding (e).

**Battle A/B.** Commit 77b6b88d adds `tests/fast_paths_battle_ab.rs`. The test runs its own binary three times, one game per process, and each child drives the battle in lockstep:
- Steps: developer save 7, then battle 6, then the game's auto-battle (F4).
- Length: 1800 updates, one update at a time.
- Recorded at each update: HP, MP, KO and the last damage dealt (from the state API), and the turn order (from `ffxu_battle_view`).

The three runs: fast paths on, on again (the control), and off (`FFXU_FAST_*=0`).
- An update-by-update comparison failed, and the control showed why. The game itself drifts by one update at the battle's start: with the fast paths on, the two runs first differ at update 14, while on vs off first differ at update 13.
- The test therefore compares events in order, ignoring timing. An event is a change of who is acting, of the turn order's actors, or of any battler's HP/MP/KO/damage.
- Result (`.scratch/review/battle-ab-2.log`, list in `battle-ab-events.txt`):
  - events: on 17, control 17, off 23;
  - all 17 shared events are identical in every pair, and 11 of them are hits;
  - the damage is the same: 138 to Tidus, 138 to Wakka, 44/39 to the monster;
  - the turn order is the same.
- The off run reached more events in its 1800 updates; the shorter runs match it from the start.

## Findings and fixes

(a) **Known deviation, accepted: `skeleton_bounds` skips the game's `PhyreMalloc`/free scratch array.**
- Documented in `skeleton_bounds.rs:8`.
- The heap metadata and the freed scratch bytes differ from the game's; nothing reads them afterwards.
- The game's allocation-failure path (return 0xd) can no longer happen.
- The outputs (bounds and joint matrices) are exact, as shown above. No fix.

(b) **Minor: `calc_element` returns "handled" after a failed `call_cdecl`** (`calc_element.rs:873-874`, `:919-921`).
- A failed `Exec::call` happens only while the executor is stopping, so the game is shutting down anyway.
- Follow-up: fall back to `next`, or leave it as it is.

(c) **Fixed in 4bf08231 (`GameHost.cs:196-204`): the kill switches were env-only.**
- New player flags: `--no-fast-paths`, `--no-fast-skeleton-bounds`, `--no-fast-calc-element` and `--fast-paths-verify`.
- Used for this review's "before" clip.
- Documented in `docs/dev-tools.md` under "Cutscene smoothness check".

(d) **Fixed in 178af2aa and 77b6b88d: there was no exactness test.**
- Added the verify mode, its live test and the battle A/B test above.

(e) **Coverage gap, follow-up: five `calc_element` branches were never taken in any run.**
- The branches: `given_world`, `given`, `quat`, `restore_66`, `id_206a`.
- They are ported 1:1 but unproven live.
- Find a save that reaches them (e.g. `restore_66` is chr 0x66), then run `--fast-paths-verify` there.

Safety (no finding):
- Every arena index is bounds-checked; unmapped or odd layouts fall through to `next`.
- The scratch `RefCell` borrow is never held across `Exec::call`, so re-entry is safe.
- A panic in a Rust hook stays on the host's game thread, as with every other hook.
- Verify mode is off by default and costs one relaxed atomic load per call.

Interval estimator (`snapshots.rs:45`, a 5-sample trimmed median reset on room change). No finding.
- A load hitch no longer spoils the next 30+ updates.
- Pauses, Esc and loads reset or hold it.
- ×1, ×2 and ×4 were all measured by the lane.

Blends (`ScreenFilterView`, `ClassicMaterials.SetLook`): lerp by `view.Alpha`, snap on `view.Cut`. No finding.
- No lag: they move to the drawn moment.
- Classic now blends too. That is smoother, not a change in what is drawn.

## Checks (on 1650ed1b unless noted)

- `tools/native.sh clippy`: clean (`.scratch/review/clippy-merged.log`, `clippy-ab.log`).
- `tools/native.sh test`: 484 passed, 0 failed, 3 ignored. Before review: 477/0/3. Includes the live verify test.
  - Native build and `install-unity linux`: OK. The last merge brought no native changes.
- `tools/unity.sh check`: ok (`unity-check-merged.log`).
- `tools/unity.sh test EditMode "Cutscene|Smooth|Frame|Camera|Anim"`: 300 total, 298 passed, 0 failed, 2 skipped.
- `tools/unity.sh build linux64`: succeeded (0 errors).
- `tools/xleft.sh sweep 7 15 27`:
  - 3/3 PASS, 3/3 exact map/update matches;
  - mean RGB 9.126 / 6.896 / 6.681 (median 6.896, worst 9.126 of 255).
- Battle A/B: PASS, as described above.
- Own ×2 clip on a cutscene the lane did not try: Djose Highroad `djyt01`, developer save 46, story 971.
  - Remastered, x-left `--exclusive`, 60 fps, 5 s.
  - Before: `--no-fast-paths`. After: the default.

  | | before | after |
  |---|---|---|
  | host updates/s | 23.5 | **37.4** |
  | ticks per update | 1.71 | 1.07 |
  | update_ms mean / p95 / max | 33.7 / 34.4 / 1203.9 | **11.9 / 13.9 / 62.2** |
  | work mean / p95 / p99 (ms) | 7.71 / 19.21 / 44.87 | 7.96 / 18.97 / 45.97 |
  | render mean / p95 / p99 (ms) | 1.17 / 1.75 / 5.67 | 1.11 / 1.65 / 3.31 |
  | GPU mean / p95 / p99 (ms) | 4.59 / 5.26 / 5.59 | 4.70 / 5.36 / 5.61 |
  | frames with alpha = 1 (stepped) | 27% | 14% |
  | frames over 16.7 ms work | 20 | 15 |

  - Work is main-thread work minus present/target-fps waits; render and GPU are flat.
  - GC: the self-test reports no managed allocation from either path. The fast paths are native and allocate nothing per call.
  - Both runs' logs: 0 exceptions (log-scan).
  - Clips: `.scratch/cutscene-smooth/review-{before,after}-djyt01-x2.mp4`.
  - Runs:
    - before `20261210-065558-1299984`;
    - after `20261210-065411-1260223`.
  - The first "before" run (`20261210-065202-1219629`) timed out in the self-test's 60 s boot stage. It was a cold start: the first room import ran to 58.6 s in a fresh folder. It is not a product fault.
- IL2CPP: the review's C# change is four `GameSettings.Flag` reads and `Environment.SetEnvironmentVariable`, with no reflection or generics.
- `python3 -I tools/check-privacy.py`: clean before every commit.

## Owner check

Play Mushroom Rock Ridge (`kino02` crusade gathering) and the Djose Highroad (`djyt01`) at ×2 and ×4 in Remastered:
- Camera pans, characters and fades should move smoothly, without the 15–25 fps framiness or the judder after a load.
- A battle should play the same as before: the same damage and the same turn order.
- If anything looks off, start the player with `--no-fast-paths` to compare.

## Follow-ups

1. Cover the five unreached `calc_element` branches (`given_world`, `given`, `quat`, `restore_66`, `id_206a`) with a `--fast-paths-verify` run on a save that reaches them.
2. `calc_element.rs:873/:920`: after a failed `call_cdecl`, decide whether the hook should report "handled" or fall back.
3. The self-test's 60 s "initial boot" stage can run out on a cold data folder. Give it the 120 s that other self-tests use since B128.
4. Run the verify mode once in each new area as it is played, e.g. as an optional step in the release census.
