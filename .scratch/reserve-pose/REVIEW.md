review reserve-pose: land
fd49c23b

# Review of B145 reserve-pose

Reviewed head `a66741fb` (merged `ffxu-dev` at `2fce2102`, no newer commits on `ffxu-dev`). All 8 party battle idles (`c001` 0x109e, `c002` 0x1047, `c003` 0x1000, `c004` 0x1006, `c005` 0x1011, `c006` 0x1003, `c007` 0x1000, `c008` 0x1000) were verified against each character's `.chr` slot-1 system motion table (`[0x10]`), `resident1.mgrp` scripts/marks (all loop full clips with zero root drift and clean loop seams), X-mirror math (`S·M·S`), and live active CTB portraits (`c001`–`c007` all observed live in reserve and matching active `PersonFrame` scale to ~0.1 unit).

## Findings and fixes

1. **High — Idle clock advanced while paused and ignored multi-tick ×2/×4 speed** (`StateView3D.cs:1424`, `ReserveIdle.cs`, commit `2f0e21af`): driving reserve idles from `(gameUpdate - 1 + actorAlpha) / 30` kept animating under the game's own Pause (`World.Paused`) and the Esc menu (`Menus.EscMenu`) where `Snapshot.Update` keeps ticking, and ran slow at ×2/×4 when updates fold multiple game ticks. Replaced with `ReserveIdle.Clock` blending `Snapshot.GameTime` between updates and holding steady while `World.Paused || Menus.EscMenu`, with smooth unpause and reopen anchoring. Added EditMode test `ClockBlendsBetweenUpdatesAtAnySpeedAndHoldsWhilePaused`.
2. **Medium — First swap-screen open blocked main thread ~21 ms and clip cache was unbounded** (`StateView3D.cs:1418`, `ReserveIdle.cs:129`, `BattlePortraits.cs:807`, commit `33aefdf6`): `ffxu_classic_motion_clip` takes 4.2–7.7 ms per character (~21 ms for 4 reserve members). Added thread-safe background loading (`ReserveIdle.TryFor` via `Task.Run`), gated `BattlePortraits.DrawCell` on `StateView3D.IsReserveIdlePending` so there is no T-pose flash while loading, and capped `ReserveIdle.Cache` at `MaxCacheEntries = 64`. Added EditMode test `TryForLoadsOffMainThreadAndCacheStaysBounded`.
3. **Medium — Swapped `c004`/`c005` comments, missing `c008` Seymour, and stale `_reserveClips` pruning** (`ReserveIdle.cs:20-31`, `StateView3D.cs:164, 1331, 1344, 2314`, commit `84b0b8fa`): `c004` is Kimahri and `c005` is Wakka (comments swapped), and `c008` Seymour has battle idle `0x1000` (50f, 156 bones). Fixed `SetPortraitReserveSlots` pruning condition (`_reserveClips.Count > 0` instead of `> _portraitReserveSlots.Count`), cleared reserve slot state on actor node replacement, battle exit, and `OnDestroy`. Updated `ReserveIdleTests`.
4. **Low — Native clip bounds guards, missing C header declaration, and missing ABI tests** (`native/ffx-import/src/chars.rs:156`, `native/include/ffx_unity_classic.h`, `native/ffx-unity-core/src/abi/classic.rs`, commit `fd49c23b`): guarded `MotionClip::from_clip` against zero frames/bones/rate and checked capacity overflow, declared `ffxu_classic_motion_clip` in `ffx_unity_classic.h`, added FFI bad-argument unit tests and `c001`–`c008` archive ABI checks.

## Checks

- `tools/unity.sh check` (at `fd49c23b`): `FFXU compile ok`
- `tools/unity.sh test EditMode "Portrait|BattleMenu|ReserveIdle"`: 45/45 passed, 0 failed
- `tools/unity.sh test EditMode` (full suite): 2044 total, 2034 passed, 0 failed, 10 skipped
- Native: `tools/native.sh clippy` clean; `cargo test --release -p ffx-import chars::tests` 4/4 passed (`c001`–`c008`); `tools/native.sh test` 346 unit + integration tests passed, 0 failed, 0 skipped
- `x-boss` hidden (`devsave 52`, `battle 34,0,0`):
  - `part2-swap` 16:9: PASS (4/4 portraits ready, `c005`/`c007`/`c001`/`c003` moved, swapped 1 → 6, 0 idle poses after shut)
  - `part2-swap` 21:9 (`1720x720`): PASS (4/4 portraits ready, all 4 moved, swapped 1 → 6, 0 idle poses after shut)
  - `part2-swap` alternate party (`--party=000102ff04ffffff`): PASS (4/4 portraits ready, `c005`/`c004`/`c006`/`c007` moved, swapped 0 → 3, 0 idle poses after shut)
  - `--selftest-portraits`: PASS (5/5 avatars saved, 0 without a picture; also verified active `c001`/`c003`/`c005` framing matches reserve)
- `x-left` GPU (`tmc`, `1280x720`): `part2-swap` PASS (4/4 portraits ready, all 4 moved, 0 idle poses after shut); picture pairs 0.4 s apart in both Remastered and Classic saved in `.scratch/reserve-pose/review/` (`part2-list-xleft-{remastered,classic}[-b].png`, plus `part2-list-other4-remastered.png` showing Kimahri/Lulu/Wakka/Rikku).

## Owner check

In any battle with reserve members (e.g. a 7-member save), open **Party** (swap screen) in both Remastered and Classic looks and at 16:9 / 21:9: each reserve portrait plays that character's own smooth battle idle at the same framing scale as the active CTB portraits (no T-pose flash on first open, no hitch), follows ×2/×4 game speed, freezes cleanly under game Pause and Esc, and stops posing as soon as the swap screen shuts.

## Follow-ups

None required for landing. (Al Bhed Rikku `c041` references `c007`'s `0x1000` in its `.chr` table; `c041` never has a reserve party in normal play.)
