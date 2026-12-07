ready 11c64763

# Lane B135 `selftest-fails`

## Causes and Fixes

1. **`--selftest-menu` failing 3/3 on `x-left` at phase 2 (Down tap ignored)** — `4f536701`
   - **Cause:** `TkMenuCtrlMain` (`upstream/ffx-rust/crates/ffx-menu/src/tk.rs:26243-26265`) increments `MENU_MAIN_FADE` by `+0xaa` per call to `0x1000` (28 calls before state 5 accepts Up/Down). On `x-left` (slower opening frame rate during Besaid prefetch), `UiSelfTest`'s single Down tap at `0.45 s` landed in state 1 (`fade < 0x1000`) and was dropped. `GameInput.TapUpdates` also capped hold duration at `0.25 s` wall clock, which could release a tap during a game-thread hitch before `update` moved.
   - **Fix:** Made `GameInput.StepPacedTap` hitch-safe (`HitchHoldCap = 2.0 s`, `HitchUpCap = 1.0 s` while `!paused` and `update` is stalled; keeps `0.25 s` / `0.1 s` when paused), added shared `SelfTestInput.ScanTapRetry` (update- and real-time-paced retry gate), and wired `UiSelfTest` to use it.

2. **`--selftest-ux --devsave=7` stalling at phase 2 (save-sphere choice hover)** — `4f536701`
   - **Cause:** `MenuList` switched hover handling from `PointerEnterEvent` to `PointerMoveEvent` in lane B21 (`e3ef9e10`), while `UiSelfTest.Pointer` still sent `PointerEnterEvent`. `MessageView` also gates `Rows.GameMenuOpen` on `State == 2`, dropping hovers before `choice.Drives`, and virtual devices needed `InputSystem.settings.backgroundBehavior = IgnoreFocus` on unfocused/hidden displays.
   - **Fix:** Added shared `SelfTestInput.SendPointer` / `CreateHoverEvent` (dispatching `PointerMoveEvent`), waited for `choice.Drives`, and set `IgnoreFocus` before creating the virtual keyboard.

3. **Echuilles battle bench (`--bench=battle --devsave=9 --battle=9,1,0 --look=classic`) failing with "scene did not become ready"** — `6c70dce7`
   - **Cause:** `BenchTest.Install()` ignored explicit `--devsave=9` when `--bench=battle` (hardcoding devsave 7 and `wantMap = 70`), and battle readiness required `world.MapLevel.StartsWith("/btlmap/")`, whereas Sinspawn Echuilles (`9,1,0`) fights on `/map/slik/slik11/`.
   - **Fix:** Added `BenchTest.ResolveDevSave`, `ResolveWantMap`, and `IsBattleSceneReady` (honors explicit `--devsave=N`, accepts `/map/` battles once settled, and fast-fails cutscene saves or non-starting battles).

4. **`--selftest-pose` hitting 150 s on saves 7 (`--battle=8,0,4`) and 22, plus B92 `--selftest-multipart` follow-up** — `6c70dce7`, docs `143c5e2d`
   - **Cause:** `PoseSelfTest` used `s.Update` as stall motion, so it never tripped on save 22 (Luca `/map/lchb/lchb02/`, unskippable cutscene with `PlayerControl == false` after FMV `LCI_jp.webm`) or save 7 + Garuda `8,0,4` (scripted tutorial battle blocking `BattleWindow != 0`). `MultipartBattleSelfTest` similarly waited indefinitely on Garuda `8,0,4`.
   - **Fix:** Added `SelfTestProgress.IsTitleOrOpeningMap` and `HasOpenMessage`, plus fast-fail checks in `PoseSelfTest` (5 s on settled cutscene; 5 s / 15 s / 20 s on scripted battles) and `MultipartBattleSelfTest` (5 s when tutorial dialogue stays open with command menu closed). Updated `docs/dev-tools.md`.

5. **Same-class self-test bugs uncovered by the census** — `2912c72c`
   - **`--selftest-button-prompt` (`ButtonPromptTest.cs`):** `Watch()` hashed only `s.Messages` with a 30 s limit, falsely stalling mid-cutscene on map 132 (`znkd06` campfire opening, >30 s with 0 messages). Now watches `EventFrame` (15 s limit) when `s.Messages.Count == 0`.
   - **`--selftest-saves` (`SaveTest.cs`):** Rejected `data/` under `tools/xleft.sh run` because `xleft.sh` links `data/classic` (import cache). Added `SaveTest.HasUnexpectedDataEntries` allowing only `classic` while still refusing saves/documents/settings/marker files.
   - **`--selftest-revive-targets` / `--selftest-damage-numbers` / `--selftest-weapon-group` (`BattleMenuView.cs`):** Lane B85 (`d5f21519`) routed hover to `HoverTarget` and changed `PickTarget(actor, false)` to set `_ctbHovered` instead of aiming the cursor, breaking battle self-tests that aim without confirming. Restored `PickTarget(actor, false)` to call `Aim(actor, false)` (production hover uses `HoverTarget`, clicks use `PickTarget(actor, true)` -> `ClickTarget`).
   - **`--selftest-click-move` (`ClickToMoveSelfTest.cs`):** Filtered Stage 5 talk-target candidates through `ctrl.PickTalkForTest(ray, out var picked)` to match B99's held-prop exclusion (note: Stage 5 still fails after Stage 4 camera transitions; see BACKLOG below).
   - **`SensorSelfTest.cs` doc comment:** Corrected stale `--devsave=12 --battle=34,0,0` default example to `--devsave=10 --battle=6,0,0 --language=en`.

## Verification (final merged `11c64763` / built from `afb32ae0`, doc-only merge `457e6a64`)

- `tools/unity.sh check`: **PASS** (0 errors, 15 s).
- `tools/unity.sh test EditMode SelfTestInputTests`: **31/31 PASS**; `SelfTestProgressTests`: **17/17 PASS**.
- `tools/unity.sh test EditMode` (full suite, merged HEAD): **1956 total, 1949 passed, 0 failed, 7 skipped** (12.8 s).
- `--selftest-menu --devsave=7`: `x-left` **3/3 PASS** (`20s`, `18s`, `24s`); hidden `x-boss` **3/3 PASS** (`16s`, `16s`, `16s`).
- `--selftest-ux --devsave=7`: `x-left` **3/3 PASS** (`33s`, `35s`, `34s`); hidden `x-boss` **3/3 PASS** (`32s`, `31s`, `31s`).
- `--bench=battle --devsave=9 --battle=9,1,0 --look=classic`:
  - `x-left`: **PASS** (`33s`, 292.6 fps; work 3.23/4.48/5.35 ms, render 0.74/1.02/1.26 ms, gpu 0.99/1.05/1.06 ms).
  - hidden `x-boss`: **PASS** (`30s`, 632.4 fps; work 1.51/2.35/3.03 ms, render 0.31/0.44/0.53 ms, gpu 0.38/0.56/0.98 ms).
- `--selftest-pose` on saves 7, 9, and 22:
  - Save 7 field (`--devsave=7`): **PASS** (`18s` `x-left`, `15s` `x-boss`).
  - Save 9 Echuilles (`--devsave=9 --battle=9,1,0 --pose-size`): **PASS** (`22s` `x-left`, `18s` `x-boss`).
  - Save 7 Garuda (`--devsave=7 --battle=8,0,4 --pose-size`): **fast FAIL** (`33s` `x-left`, `30s` `x-boss`: scripted battle/cutscene, command window did not open within 15 s).
  - Save 22 Luca (`--devsave=22 --pose-size`): **fast FAIL** (`56s` `x-left`, `53s` `x-boss`: cutscene active in `/map/lchb/lchb02/`, no player control for 5 s).
- All 5 `tools/release.sh` checks (`FFXU_LOG_SCAN=fail`):
  - `cameras` (`x-left`): **PASS** (`29s`); `smoke` (`x-left`): **PASS** (`15s`); `overdrive` (`x-left`): **PASS** (`27s`); `walk` (`x-boss`): **PASS** (`31s`); `menu-open` (`x-boss`): **PASS** (`18s`).
- `tools/xleft.sh sweep 7 15 27`: **PASS** (`3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.898 / 9.319`).

## Census (49 self-tests on `x-left` and hidden `x-boss`)

Note: initial census ran at `6c70dce7` (2-wide on `x-left` where some runs queued behind an exclusive GPU lock on another lane; 1-wide on hidden `x-boss`). Re-verified rows at `afb32ae0` show final times in `After`.

| Test | Box | Before | After | Time (after / census) |
| --- | --- | --- | --- | --- |
| `ops-cameras-quick` | x-left / x-boss | PASS / PASS | PASS / PASS | 29s / 27s |
| `devsave` | x-left / x-boss | PASS / PASS | PASS / PASS | 15s / 13s |
| `overdrive` | x-left / x-boss | PASS / PASS | PASS / PASS | 27s / 26s |
| `resume-control` | x-left / x-boss | PASS / PASS | PASS / PASS | 61s / 31s |
| `pc-menu-bench` | x-left / x-boss | PASS / PASS | PASS / PASS | 95s / 18s |
| `besaid` | x-left / x-boss | PASS / PASS | PASS / PASS | 76s / 13s |
| `menu` | x-left / x-boss | FAIL 3/3 / PASS | PASS 3/3 / PASS 3/3 | 20s / 16s |
| `ux` | x-left / x-boss | FAIL / FAIL | PASS 3/3 / PASS 3/3 | 34s / 31s |
| `battle` | x-left / x-boss | PASS / PASS | PASS / PASS | 106s / 23s |
| `title` | x-left / x-boss | PASS / PASS | PASS / PASS | 84s / 17s |
| `speed` | x-left / x-boss | PASS / PASS | PASS / PASS | 92s / 18s |
| `bench-echuilles` | x-left / x-boss | TIMEOUT / TIMEOUT | PASS / PASS | 33s / 30s |
| `bench-besaid` | x-left / x-boss | PASS / PASS | PASS / PASS | 89s / 27s |
| `bench-luca` | x-left / x-boss | PASS / PASS | PASS / PASS | 192s / 61s |
| `pose-7-field` | x-left / x-boss | PASS / PASS | PASS / PASS | 18s / 15s |
| `pose-9-echuilles` | x-left / x-boss | PASS / PASS | PASS / PASS | 22s / 18s |
| `pose-7-garuda` | x-left / x-boss | TIMEOUT 150s / TIMEOUT 150s | FAST FAIL (scripted) / FAST FAIL | 33s / 30s |
| `pose-22-luca` | x-left / x-boss | TIMEOUT 150s / TIMEOUT 150s | FAST FAIL (cutscene) / FAST FAIL | 56s / 53s |
| `multipart-echuilles` | x-left / x-boss | PASS / PASS | PASS / PASS | 105s / 24s |
| `multipart-garuda` | x-left / x-boss | TIMEOUT / TIMEOUT | FAST FAIL (tutorial) / FAST FAIL | 80s / 33s |
| `display` | x-left / x-boss | PASS / PASS | PASS / PASS | 62s / 10s |
| `controls` | x-left / x-boss | PASS / PASS | PASS / PASS | 62s / 17s |
| `hotkey-capture` | x-left / x-boss | PASS / PASS | PASS / PASS | 74s / 20s |
| `ops-layout` | x-left / x-boss | PASS / PASS | PASS / PASS | 62s / 18s |
| `message-fade` | x-left / x-boss | PASS / PASS | PASS / PASS | 78s / 30s |
| `menu-over` | x-left / x-boss | PASS / PASS | PASS / PASS | 64s / 18s |
| `button-prompt` | x-left / x-boss | FAIL (30s stall) / FAIL (30s stall) | PASS (`--prompt-line`) / PASS | 19s / 22s |
| `skip-fmv` | x-left / x-boss | PASS / PASS | PASS / PASS | 60s / 16s |
| `plant-stall` | x-left / x-boss | EXPECTED FAIL (5s) / EXPECTED FAIL | EXPECTED FAIL / EXPECTED FAIL | 94s / 14s |
| `saves` | x-left / x-boss | FAIL (`classic` in data) / FAIL | PASS / PASS | 26s / 17s |
| `title-reload` | x-left / x-boss | PASS / PASS | PASS / PASS | 167s / 86s |
| `formation` | x-left / x-boss | PASS / PASS | PASS / PASS | 92s / 21s |
| `cutscene-skip` (`movie`) | x-left / x-boss | PASS (`movie`) / PASS (`movie`) | PASS / PASS | 18s / 14s |
| `battle-ui` | x-left / x-boss | PASS / PASS | PASS / PASS | 98s / 35s |
| `battle-cameras` | x-left / x-boss | PASS / PASS | PASS / PASS | 32s / 31s |
| `results-glass` | x-left / x-boss | PASS / PASS | PASS / PASS | 77s / 74s |
| `portraits` | x-left / x-boss | PASS / PASS | PASS / PASS | 24s / 20s |
| `sensor` (`devsave=10 --language=en`) | x-left / x-boss | FAIL (wrong args) / FAIL (wrong args) | PASS / PASS | 56s / 48s |
| `revive-targets` (`--language=en`) | x-left / x-boss | FAIL (PickTarget aim) / FAIL | PASS / PASS | 53s / 50s |
| `effects` | x-left / x-boss | PASS / PASS | PASS / PASS | 20s / 15s |
| `water` | x-left / x-boss | PASS / PASS | PASS / PASS | 27s / 24s |
| `underwater` | x-left / x-boss | PASS / PASS | PASS / PASS | 23s / 21s |
| `sky` | x-left / x-boss | PASS / PASS | PASS / PASS | 20s / 16s |
| `click-move` | x-left / x-boss | FAIL (stage 5) / FAIL (stage 5) | FAIL (stage 5; BACKLOG) / FAIL | 40s / 37s |
| `room-graph` | x-left / x-boss | PASS / PASS | PASS / PASS | 20s / 16s |
| `room-warp` | x-left / x-boss | PASS / PASS | PASS / PASS | 30s / 23s |
| `camera-cull` | x-left / x-boss | PASS / PASS | PASS / PASS | 43s / 39s |
| `mods` (`=samples/mods`) | x-left / x-boss | TIMEOUT (missing path) / TIMEOUT | PASS / PASS | 38s / 34s |
| `bug-report` | x-left / x-boss | PASS / PASS | PASS / PASS | 22s / 19s |

## Lua API

No Lua API changes (`FFXU.Modding` untouched).

## Leftovers & BACKLOG Follow-ups

- **BACKLOG — `--selftest-click-move` Stage 5 fails after Stage 4 camera switch (`x-left` and hidden `x-boss`):** Stages 1–4 pass, and `ctrl.PickTalkForTest(ray)` picks the Besaid save sphere (`worker=18, slot=13, screen=(939,299)`), yet after Stage 4 cycles `Third person` -> `First person` -> `Game`, `MoveMouse` gets `HoveredTalkWorker == -1` and `ClickScreen` never reaches `ClickToMoveController.HandlePointerClick` (no `click at` log line). Needs investigation in `ClickToMoveController` / `CameraModes` pointer gating after leaving own-camera modes.
- **Cleanup:** Both remote run folders (`/data/shared/ffxu-runs/selftest-fails` on `x-left` and `x-boss`) cleaned with `tools/xleft.sh clean --all`; temporary scratch files under `.scratch/selftest-fails/` removed, leaving only `PROMPT.md` and `REPORT.md`.
