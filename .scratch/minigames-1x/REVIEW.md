review minigames-1x: land with follow-ups
b34c493c

# B170 minigames-1x: independent review (Gemini 4 Neon high)

Reviewed `lane/minigames-1x` from `d5e4dd07` (lane code `f747b96e` + `REPORT.md` `adede3fb` + `ffxu-dev` merge), audited all 378 event scripts and 361 monster scripts, fixed two native bugs (`9a674c9e`, `b34c493c`), and verified with native tests, EditMode tests, live runs, and `sweep 7 15 27`.

## Findings and fixes

1. **Fixed (`9a674c9e`) — `blitz_event` missed `bltz0006` (map 356, blitzball tutorial drills), and comments misdescribed map 352 (`native/ffx-unity-core/src/minigame.rs:223-242`, `docs/dev-tools.md:1067-1080`).**
   - Full-game `Native_MapJump` / `Native_MapChange` census across all 378 event scripts shows real matches (story, league, tournament, exhibition) all jump from `bltz0200 w4` to map 62 (`bltz0000`, already covered by reason 3 `BOOSTER_MAP`). Map 352 (`bltz0002`) is an unused copy only jumped to by `test21`, confirming B175.
   - However, the Blitzball Tutorial (`bltz0005`, map 355) jumps in `w0` to **map 356 (`bltz0006`)** for three interactive drills. Map 356 is not in `g_SpdCtrlExcludedMaps` (`[62, 355, 385]`), and `blitz::Layout::of_event` rejected `bltz0006`, so the tutorial drills ran at ×2.
   - Fix: match `bltz0006` alongside `Layout::of_event` in `minigame::blitz_event` (still excluding `bltz0200` team/half-time menus and `bltz0201` result screens), correct docs/comments, and add unit tests. Verified live on x-boss: map 356 drops to ×1 (`state 0x00000006`), and map 62 drops to ×1 (`state 0x00000003`).

2. **Fixed (`b34c493c`) — `Watch::scan` ignored `Script_Run` active/battle flags (`native/ffx-unity-core/src/minigame.rs:244-354`).**
   - `atel_view::read_workers` reads `level::PC` without checking `Script_Run`'s skip conditions (`worker::FLAGS & 2`, `ctrl::MODE`, or battle suspension `in_battle && flags & 4 == 0 && flags2 & 0x40 == 0`).
   - Workers disabled via `Native_00a7_WorkerClearFlag34Bit1` (used on `kami0000 w12` / `kami0300 w18`) or frozen on ctrl 0 during battles (Thunder Plains random battles, Macalania red-butterfly battles) kept stale PCs inside their loop and falsely held ×1. `STATE` was also not cleared on new-game boot in `observe()`.
   - Fix: mirror `Script_Run`'s skip check in `worker_runs` / `is_worker_running`, pass `in_battle` into `Watch::scan`, reset `STATE` in `observe()`, and add unit test `stopped_paused_and_battle_suspended_workers_do_not_hold_x1`.

3. **Census & live semantics verified (no false positives; four non-clock reaction games noted as follow-ups).**
   - All 10 matched clock workers (`bika0000 w30`, `bika0100 w35`, `bika0200 w45`, `bika0300 w48`, `hiku1500 w34`, `ssbt0300 w30`, `lmyt0000 w35`, `mcfr0100 w37`, `mcfr0200 w26`, `nagi0000 w82`) are verified true positives: all 4 Calm Lands trainer courses (`v116` 1..4), Remiem race, both Macalania butterfly zones, and all 10 Cactuars (including Elio on both Airship Deck variants `hiku1500` and `ssbt0300`). Full-game text search confirms no other event has an on-screen `Time:` clock.
   - Zero false positives across 329 map-table events (shops, save spheres, primers, gil, `bltz0200` menus rejected) and 0/361 monster scripts.
   - All 10 clock workers are `type 4` (`index < actor_count`), park at `e1: WaitForever` (level 0) outside the game, run the loop at level 1 when active, and return to `e1` via `end` or `op_54` (`atel_exec_return(id, 0, 0)`).
   - Native safety & B163 behavior: read-only, zero allocation after warm-up (32-entry cache, reused worker Vec, stack buffers), `is_mapped` + `catch_unwind` guarded, `ffx_unity_core.h` / `abi/minigame.rs` / `FfxGame.Minigame.cs` agree, `nm -D` exports `T ffxu_minigame_state`, IL2CPP-safe, B163 toast/2 s tail/speed-restore/non-persistent setting intact. Garuda's +12 µs in the lane's report was mainly the one-time `clock_loops` parse (~2.2 ms / 600 updates) plus minor per-worker checks; field median on `kami0000` after Fix 2 is 26.1 µs (`p99` 62.2 µs).

## Checks (at `b34c493c`)

| Check | Result |
|---|---|
| `tools/native.sh clippy` | exit 0, clean |
| `tools/native.sh test` | core 397 passed, 0 failed, 2 ignored; integration 1+1+2+2+1 passed; 0 game-gated skipped |
| `tools/native.sh build linux && install-unity linux` | built & installed at `b34c493c`; `nm -D` shows `T ffxu_minigame_state` |
| `tools/unity.sh check` | `FFXU compile ok` |
| `tools/unity.sh test EditMode "Minigame\|GameSpeed\|Speed"` | 40/40 passed, 0 failed |
| Live x-left: devsave 28 `--minigame-warp=62,0` (`bltz0000`) | dropped to ×1 (`state 0x00000003`, a booster map), 0 errors (`20261209-161205-3566794.log`) |
| Live x-boss: devsave 28 `--minigame-warp=356,0` (`bltz0006`) | dropped to ×1 (`state 0x00000006`, a blitzball match), 0 errors (`20261209-161540-3666664.log`) |
| Live x-boss: devsave 52 warp `140,0` → leave `263,0` (`kami0000`) | PASS: dropped (`state 0x000c0001`), restored to ×2 after 2 s tail (`20261209-161700-3703098.log`) |
| `tools/xleft.sh sweep 7 15 27` (x-left) | 3/3 PASS, 3/3 exact map/update matches, median/worst mean RGB diff 6.900 / 9.343 |
| `python3 -I tools/check-privacy.py` | clean |

## Owner check

At ×2, play a Calm Lands chocobo course, the Remiem chocobo race, a Macalania butterfly hunt, a Bikanel/Airship cactuar hide-and-seek, a blitzball match, and the blitzball tutorial drills. Each should toast, drop to ×1 while active, and return to ×2 about 2 s after ending (including blitzball half-time/results menus). Normal walking, shops, and battles (including Thunder Plains random battles) should stay at ×2.

## Follow-ups

1. Four real-time reaction/chase segments have no clock or raw-pad loop and are not caught by a general class marker: Mt. Gagazet Cave First Trial (`mtgz0700 w22`, Wakka's spinning-ring blitzball throw), Bevelle Cloister moving conveyor (`bvyt1100 w0`), Inside Sin Nucleus falling icicles (`sins0500`), and Macalania Temple Guado escape (`maca0100`/`maca0200`).
2. Add a developer save or save-fixture path that can launch a clock mini-game live to exercise reason 5 end-to-end in `--selftest-minigame` (currently proven by native census and unit tests).
3. Thunder Plains strike-window vs whole-area ×1 remains an owner decision (B163 follow-up 1).
