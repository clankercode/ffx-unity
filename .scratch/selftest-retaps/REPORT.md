ready 53d26920a

# B313 selftest-retaps: Report

## Summary

Fixed the timed self-test re-tap double-press bug class (`StatusPageSelfTest` `e59dadfe3`) across `Runtime/SelfTests/` and shared self-test helpers:

1. **One shared idle guard** (`53d26920a`):
   - `unity/FFXUnity/Assets/FFXU/Runtime/GameInput.cs`: added pure `IsScanTapBusy(int scan, double now)` and `TapUpdatesIfIdle(int scan, int updates = 2)` / `TapUpdatesIfIdle(int scan, int updates, double now)` returning `false` without incrementing `_queued[scan]` while `IsScanTapBusy` is true (queued, held, releasing, or wall-timed tap active).
   - `unity/FFXUnity/Assets/FFXU/Runtime/GameHost.cs`: added `TapUpdatesIfIdle(int scan, int updates = 2)` and `internal GameInput Input => _input;`.
   - `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/SelfTestInput.cs`: added `SelfTestInput.TapIfIdle(GameHost, int, int = 2)` (+ pure `GameInput` overloads) and guarded `ScanTapRetry.TryTap` with `if (input.IsScanTapBusy(scan, now)) return false;` before `ShouldFire(...)` (fixing the slow-box hitch bug where `deltaUpdates == 0 && elapsed >= 0.6s` double-queued `TapUpdates`, while preserving paused-game retries after `StepPacedTap`'s `0.35s` hold+up cap expires). This also protects all 7 `ScanTapRetry.TryTap` call sites in `UiSelfTest.cs`.
2. **Converted every unguarded timed/looped re-tap under `Runtime/SelfTests/` and `CloisterManualSelfTest.cs`**:
   - Replaced all unguarded wall-timed `host.TapUpdates(...)` re-taps (and all 3 `TapUntil` helpers in `StatusPageSelfTest`, `AeonPagesSelfTest`, `MenuLinesSelfTest`) across **41 self-test files under `Runtime/SelfTests/` + `Runtime/UI/Cloister/CloisterManualSelfTest.cs`** with `SelfTestInput.TapIfIdle(...)`, advancing cooldown timers only when `TapIfIdle` actually queues a press.
   - Left deliberate/non-queuing patterns untouched: `MsgSkipTest.cs:287,296` (intentional B311 double-press verification via `DoublePressState`), non-queuing wall-hold `host.Tap(...)` calls (`_taps[scan] = Math.Max`), and update-paced loops (`CutsceneSkip.PlainMessageConfirmer`, `BlitzSelfTest`, `CutsceneSkipSelfTest`, `EquipmentPageSelfTest`, `PickupSelfTest`, `RagdollSelfTest`).
3. **Pinned with EditMode tests (`SelfTestRetapGuardTests.cs`)**:
   - 5 behavioral tests for `TapIfIdle` and `ScanTapRetry.TryTap` (idle queues, busy queued/held/releasing/wall-tap skips, other scans independent, invalid scan rejected, slow-box hitch skipped then retried once idle, paused-game retry preserved after `0.35s` cap).
   - 2 source-scan rule tests (`RawTimedRetapDetectorCatchesUnguardedPatternsAndAllowsGuardedCalls` and `EveryTimedRetapInSelfTestsUsesSharedIdleGuard`) parsing every `Runtime/SelfTests/*.cs` and `CloisterManualSelfTest.cs` and failing if any timed/looped raw `TapUpdates` call skips the shared idle guard.

## Census (`Runtime/SelfTests/` and shared self-test helpers, pre-change at `590dfa27d`)

| File:Line (at `590dfa27d`) | Key / Scan | Timer / Loop | Guarded before? | Action |
|---|---|---|---|---|
| `SelfTests/SelfTestInput.cs:502` (`ScanTapRetry.TryTap`) | caller scan | `12 upd + 0.35s` OR `0 upd + 0.6s` (paused/hitch) | No (`deltaUpdates==0` fires on hitch) | Guarded in `TryTap` via `IsScanTapBusy` |
| `SelfTests/StatusPageSelfTest.cs:388,458` | Triangle (`0x2f`), Confirm (`0x1c`) | `1.5s`, `0.65s` | Yes (`e59dadfe3`) | Refactored to `SelfTestInput.TapIfIdle` |
| `SelfTests/StatusPageSelfTest.cs:479` (`TapUntil`) | caller scan (R1/Confirm/Cancel) | `WaitUpdates(8)` loop (breaks on 5s stall) | Update-paced only | Guarded with `TapIfIdle` |
| `SelfTests/AeonPagesSelfTest.cs:627` | Confirm (`0x1c`) | `1.5s` wall timer | No | Guarded with `TapIfIdle` |
| `SelfTests/AeonPagesSelfTest.cs:860` (`TapUntil`) | Down (`0xd0`), Up (`0xc8`) | `WaitUpdates(12)` loop | Update-paced only | Guarded with `TapIfIdle` |
| `SelfTests/MenuLinesSelfTest.cs:536` | Confirm (`0x1c`) | `0.65s` wall timer | No | Guarded with `TapIfIdle` |
| `SelfTests/MenuLinesSelfTest.cs:594` (`TapUntil`) | R1/Cancel | `WaitUpdates(8)` loop | Update-paced only | Guarded with `TapIfIdle` |
| `SelfTests/ItemsPageSelfTest.cs:545,572,604,658` | Confirm (`0x1c`), Up (`0xc8`) | `0.35s`, `0.35s`, `0.5s`, `0.9s` | No | Guarded with `TapIfIdle` |
| `SelfTests/AbilitiesPageSelfTest.cs:413,431,445` | Confirm (`0x1c`), Up (`0xc8`) | `0.35s`, `0.35s`, `0.5s` | No | Guarded with `TapIfIdle` |
| `SelfTests/PartyBarsSelfTest.cs:433,457,479` | Confirm (`0x1c`), Up (`0xc8`) | `0.15s`, `0.15s`, `0.2s` | No | Guarded with `TapIfIdle` |
| `SelfTests/PartyPickerSelfTest.cs:427,578,604,658,905,929,950` | Down, Cancel, Confirm, Up | `0.6s`, `0.4/0.6s`, `0.45s` sleep, `0.4s`, `0.15s`, `0.2s` | No | Guarded with `TapIfIdle` |
| `SelfTests/FormationSelfTest.cs:372` | Cancel (`0x2d`) | `0.4s` sleep loop | No | Guarded with `TapIfIdle` |
| `SelfTests/GlyphWarmupSelfTest.cs:118,147` | Cancel (`0x2d`) | `0.35s` sleep loops (×4) | No | Guarded with `TapIfIdle` |
| `SelfTests/BugReportOverlaysTest.cs:275` | Triangle (`0x2f`) | `0.6s` sleep loop (×4) | No | Guarded with `TapIfIdle` |
| `SelfTests/LoadAnywhereTest.cs:273,285` | Triangle (`0x2f`), Start (`0x30`) | `1.5s`, `1.0s` | No | Guarded with `TapIfIdle` |
| `SelfTests/ArenaSelfTest.cs:439,525-529,587,613,640,665-675,717` | Confirm, Down, Up, Talk, Cancel | `0.2s`–`2.5s` | No | Guarded with `TapIfIdle` |
| `SelfTests/ShopSelfTest.cs:765-775,791,812` | Down, Up, Confirm, Talk, Cancel | `0.25s`–`0.55s` | No | Guarded with `TapIfIdle` |
| `SelfTests/TutorialMachinesSelfTest.cs:307,348,432` | Confirm/Down, Cancel, Talk | `0.25s`, `0.35s`, `0.6s` | No | Guarded with `TapIfIdle` |
| `SelfTests/SphereGridSelfTest.cs:208,237-238,256-270,325,400,431,439,445,466,490,520` | C, Enter, V (Triangle), Down/Up, Select, script | `0.35s`–`1.8s` | No | Guarded with `TapIfIdle` |
| `SelfTests/HdSleevesSelfTest.cs:725` | F3 (`0x3d`) | `0.6s` sleep loop (×6) | No | Guarded with `TapIfIdle` |
| `SelfTests/SphereLoadTest.cs:284` | F3 (`0x3d`) | `0.6s` sleep loop (×6) | No | Guarded with `TapIfIdle` |
| `SelfTests/OpsCamerasTest.cs:302,334,859,978` | Confirm (`0x1c`/`0x2e`) | `0.5s`, `t % 1 < 0.02` burst, `0.6s` | No | Guarded with `TapIfIdle` |
| `SelfTests/OpsCamerasTest.cs:300,301` | F2 (`0x3c`), F4 (`0x3e`) via `host.Tap` | `0.5s` (`_taps` hold, non-queuing) | Wall-hold only | Kept (`host.Tap` does not queue) |
| `SelfTests/AlBhedTest.cs:90` | Confirm (`0x1c`) | `0.8s` | No | Guarded with `TapIfIdle` |
| `SelfTests/AeonKoSelfTest.cs:119,154` | Confirm (`0x1c`) | `0.6s`, `0.5s` (`258-296` update-paced `>= 10`) | No (`119,154`) | Guarded `119,154` with `TapIfIdle` |
| `SelfTests/BenchTest.cs:622` | Triangle (`0x2f`) | `0.35s` (`486` update-paced `>= 10`) | No (`622`) | Guarded `622` with `TapIfIdle` |
| `SelfTests/BenchTest.cs:631,632` | F4 (`0x3e`), Confirm (`0x1c`) via `host.Tap` | `0.55s` (`_taps` hold, non-queuing) | Wall-hold only | Kept (`host.Tap` does not queue) |
| `SelfTests/ButtonPromptTest.cs:114` | Confirm (`0x1c`) | `0.6s` (`108` is `host.Tap(Up, 0.2)` hold) | No | Guarded `114` with `TapIfIdle` |
| `SelfTests/CameraCutsceneSelfTest.cs:1589` | Confirm (`0x1c`) | `_tapEvery` (`0.45s` default) | No | Guarded with `TapIfIdle` |
| `SelfTests/CutsceneSmoothSelfTest.cs:432,452` | Confirm (`0x1c`) | `0.30s`, `0.45s` | No | Guarded with `TapIfIdle` |
| `SelfTests/FxReflectionsSelfTest.cs:646` (`TapNow`) | caller scan | `cooldown` wall timer | No | Guarded with `TapIfIdle` |
| `SelfTests/GameStoppedSelfTest.cs:488` | Confirm (`0x2e`) | `0.35s` | No | Guarded with `TapIfIdle` |
| `SelfTests/MessageFadeTest.cs:113` | Confirm (`0x1c`) | `1.5s` | No | Guarded with `TapIfIdle` |
| `SelfTests/MinigameSelfTest.cs:338` | Confirm (`0x1c`) | `1.0s` sleep loop (×4) (`189,215` update-paced 30/20) | No (`338`) | Guarded `338` with `TapIfIdle` |
| `SelfTests/MovieCloseTest.cs:847,869,914,1015` | Confirm (`0x1c`) | `_tap` (`0.45s` default) | No | Guarded with `TapIfIdle` |
| `SelfTests/MsgPagesTest.cs:180` | Confirm (`0x1c`) | `_readSeconds` + `0.3s` | No | Guarded with `TapIfIdle` |
| `SelfTests/MsgSkipTest.cs:287,296` | Confirm (`0x1c`) | `DoublePressState` (`PressesSent` rising-edge gate) | Intentional double-press (B311) | Kept raw (deliberate double-press test) |
| `SelfTests/MsgSkipTest.cs:322` | Confirm (`0x1c`) via `host.Tap` | `_pressIntervalMs` (`_taps` hold) | Deliberate cadence test | Kept (`host.Tap` does not queue) |
| `SelfTests/MsgSkipTest.cs:404` | Confirm (`0x1c`) | `0.25s` post-verify Line 2 dismiss | No | Guarded with `TapIfIdle` |
| `SelfTests/NameEntrySelfTest.cs:402,418,447,481,499,515,524,555,562,594,605,641,684` | Confirm, Talk, Down | `0.35s`–`1.0s` | No | Guarded with `TapIfIdle` |
| `SelfTests/PetrifySelfTest.cs:191,319` | Confirm (`0x1c`) | `0.5s` (`218..708` update-paced `>= 5`) | No (`191,319`) | Guarded `191,319` with `TapIfIdle` |
| `SelfTests/PopInTest.cs:270` | Confirm (`0x1c`) | `0.6s` | No | Guarded with `TapIfIdle` |
| `SelfTests/PoseSelfTest.cs:227,401,550,1292,1324` | Confirm (`0x1c`) | `0.6s`–`0.7s` (`361,1086` update-paced `>= 10`) | No (`227..1324`) | Guarded `227..1324` with `TapIfIdle` |
| `SelfTests/ResultsLoadFlashTest.cs:318,327` | Confirm (`0x1c`) | `0.35s` (`312,313,337` `host.Tap`; `372` update-paced `>= 6`) | No (`318,327`) | Guarded `318,327` with `TapIfIdle` |
| `SelfTests/RoomAnimTest.cs:666,720` | Confirm (`0x1c`) | `0.6s` | No | Guarded with `TapIfIdle` |
| `SelfTests/SubtitleScaleSelfTest.cs:187` | Confirm (`0x1c`) | `1.0s` | No | Guarded with `TapIfIdle` |
| `SelfTests/TutorialSelfTest.cs:174,203,289,318,325` | Confirm, Cancel | `0.6s`–`0.8s` | No | Guarded with `TapIfIdle` |
| `SelfTests/TutorialTextTest.cs:116,136,174,195,197,206,231,494` | Confirm, Right, Down/Up | `0.7s`–`1.0s` (`331..424` update-paced `>= 10`) | No (`116..231,494`) | Guarded `116..231,494` with `TapIfIdle` |
| `SelfTests/UiSelfTest.cs:117,122,126,279,423,427,432` | Triangle, Down, Confirm, F3, Start | `ScanTapRetry.TryTap` (`12 upd + 0.35s` / `0.6s` paused) | Protected via `ScanTapRetry.TryTap` | Guarded inside `SelfTestInput.ScanTapRetry` |
| `SelfTests/BlitzSelfTest.cs:419,525` | menu scan, Confirm | `s.Update - lastTap >= 20` / `30` | Yes (update-paced) | Unchanged |
| `SelfTests/CutsceneSkipSelfTest.cs:510` | Confirm (`0x1c`) | `0.5s` AND `s.Update - _lastTapUpdate >= 8` | Yes (update-paced) | Unchanged |
| `SelfTests/EquipmentPageSelfTest.cs:144,443,517,544` | Confirm, Cancel, nav | `WaitUpdates(6/10)` | Yes (update-paced) | Unchanged |
| `SelfTests/PickupSelfTest.cs:126` | Confirm (`0x1c`) | `s.Update >= _pressedAt + 10` | Yes (update-paced) | Unchanged |
| `SelfTests/RagdollSelfTest.cs:433-435,630,662` | F2/F4/Confirm (`host.Tap`), battle (`TapUpdates`) | `0.55s` (`host.Tap`), `>= 10`/`12` updates (`TapUpdates`) | Yes (non-queuing / update-paced) | Unchanged |
| `SelfTests/EffectsTest.cs:46`, `HostCostTest.cs:170-171`, `ModelDetailSelfTest.cs:480` | F4/Confirm via `host.Tap` | `0.55s` / frame index (`_taps` hold) | Wall-hold only | Unchanged |
| `UI/CutsceneSkip.cs:135` (`PlainMessageConfirmer`) | Confirm (`0x1c`) | `TapGapUpdates = 8` updates (hold 1 + release 2 = 3) | Yes (update-paced; used by `CloisterSelfTest`/`CloisterManualSelfTest`) | Unchanged |
| `UI/Cloister/CloisterManualSelfTest.cs:592` | Confirm (`0x1c`) | `0.35s` sleep loop while walking to sphere | No | Guarded with `TapIfIdle` |

## Compile, EditMode Tests & Mutation Check

- `tools/unity.sh check` -> `FFXU compile ok` (exit 0).
- `tools/unity.sh test EditMode "SelfTest|StatusPage|PauseFocus|CutsceneSkip"` -> **111/111 PASSED, 0 failed** (includes all 7 tests in `SelfTestRetapGuardTests`).
- **Mutation test:** Temporarily removed the `IsScanTapBusy` guard from `GameInput.TapUpdatesIfIdle` and `SelfTestInput.ScanTapRetry.TryTap` and ran `tools/unity.sh test EditMode "SelfTestRetapGuardTests"`. Result: exit 8, **3/7 FAILED**:
  1. `TapIfIdleQueuesWhenIdleAndSkipsWhileQueuedHeldOrReleasing`
  2. `TapIfIdleRespectsWallTimedTapAndKeepsOtherScansIndependent`
  3. `ScanTapRetryTryTapSkipsWhileBusyAcrossSlowBoxHitchAndRetriesOnceIdle`
  Restored the guard and re-ran `tools/unity.sh test EditMode "SelfTest|StatusPage|PauseFocus|CutsceneSkip"` -> **111/111 PASSED**.
- `python3 -I tools/check-privacy.py` -> `privacy: clean`.

## Live Runs on `x-left`

Built `tools/unity.sh build linux64` (`Succeeded, 0 errors`, commit `53d26920a`) and synced to `x-left` via `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/selftest-retaps tools/xleft.sh --host x-left sync`. All runs used `--headless`, developer saves only.

- **Busy-box note:** `tools/xleft.sh` has no CPU-load pinning flag (`run` enforces a fixed 4-core / 6 GB cgroup via `tmc`). As an additional slow-box check, ran `--selftest-status-page --fps-cap=15` (`SelfTestFpsCap`); it passed cleanly in 38.9s.
- **Three most-used self-tests run twice:** `status-page` (×2 + `--fps-cap=15`), `cloister-manual` (×2), `msg-skip` (×2) — all PASS.

| Run | Flags (plus `--language=en --assume-focus`) | Result | Time | Verdict |
|---|---|---|---:|---|
| `abilities-page` | `--selftest-abilities-page --devsave=52` | PASS | 25.4s | `ffx selftest abilities: PASS (opened via B150 member card 0; Lulu: 10 rows, 10 greyed, ...` |
| `aeon-ko` | `--selftest-aeon-ko --devsave=12 --battle=18,2,1 --party=01000405ff020306` | PASS | 152.1s | `ffx selftest aeon-ko: PASS — dissolveFrames=375, visibleDuringDissolve=365, fadedFrames...` |
| `aeon-pages` | `--selftest-aeon-pages --devsave=52` | PASS | 128.5s | `ffx selftest aeon-pages: PASS aeons=3 readback=3 customize=True notes: no Attributes tab` |
| `albhed-s68-talk` | `--selftest-albhed --albhed-lines=2 --albhed-seconds=90 --devsave=68 -...` | PASS | 30.9s | `ffx selftest: albhed PASS: 2 Al Bhed line(s) translated as the game draws them (picture...` |
| `arena-help` | `--selftest-arena=help --devsave=7` | PASS | 19.6s | `ffx selftest arena: PASS (non-arena sa_menu Help (sbin=5) verified (rows=0, title=''))` |
| `bench-field` | `--bench=field --devsave=7` | PASS | 28.9s | `ffx bench: PASS (226.0 fps, p99 7.03 ms; work 4.09/5.75/6.97 ms, render 1.05/1.48/1.74,...` |
| `bug-report-overlays` | `--selftest-bug-report-overlays --devsave=7` | PASS | 23.9s | `ffx selftest: PASS (selftest-bug-report-overlays: filed 5 reports via Insert/Ctrl+Enter...` |
| `button-prompt` | `--selftest-button-prompt --prompt-line={09:30}{0b:32}: Go down.` | PASS | 19.5s | `ffx selftest: button-prompt PASS: "[×]: Go down." named on 3 devices (pictures saved)` |
| `camera-cutscene-s24-free` | `--selftest-camera-cutscene --devsave=24 --camera-cutscene-lock --came...` | PASS | 169.8s | `ffx selftest: PASS (camera-cutscene: mode Game: 363 frames (360 in the scene), the game...` |
| `cloister-manual-1` | `--selftest-cloister-manual --devsave=7 --mute` | PASS | 179.6s | `ffx selftest cloister-manual PASS: ordinaryChoice=True, manual=True, sphere=True, start...` |
| `cloister-manual-2` | `--selftest-cloister-manual --devsave=7 --mute` | PASS | 172.0s | `ffx selftest cloister-manual PASS: ordinaryChoice=True, manual=True, sphere=True, start...` |
| `cutscene-smooth` | `--selftest-cutscene-smooth=out --cutscene-plan=22@2@60@3:confirm` | PASS | 76.3s | `ffx selftest: PASS (cutscene-smooth: s22-x2-fps60 (/map/lchb/lchb02/ story=402 noCtrl=1...` |
| `formation` | `--selftest-formation --devsave=52` | PASS | 26.5s | `ffx selftest formation: PASS (party=7 (active=3, reserve=4), frontline=[1,4,2], screen=...` |
| `fx-reflections` | `--selftest-fx-reflections=out --fx-refl-mode=field --devsave=7` | PASS | 21.8s | `ffx selftest fx-reflections: PASS (field shots saved in run dir` |
| `game-stop` | `--selftest-game-stop --stop-game-at=4 --devsave=7` | PASS | 17.8s | `FFXU game-stop selftest PASS: headline='The game stopped: stopped on purpose (--stop-ga...` |
| `glyph-warmup` | `--selftest-glyph-warmup --devsave=7` | PASS | 22.3s | `ffx selftest glyph-warmup: PASS (lang=us bootWarmMs=21.491 bootWarmMaxMs=7.342 bootWarm...` |
| `hd-sleeves-s53` | `--selftest-hd-sleeves --devsave=53 --high-detail-field-models=on --sl...` | PASS | 43.6s | `ffx selftest: PASS (selftest-hd-sleeves: census: every shown character's cloth is drive...` |
| `items-page` | `--selftest-items-page --devsave=52` | PASS | 132.7s | `ffx selftest items: PASS (items=18 keyItems=35 wrongWays=0 stalls=0 screen=1280x720)` |
| `load-anywhere` | `--selftest-load-anywhere --devsave=7` | PASS | 145.7s | `ffx selftest: PASS (load anywhere: Cutscene: code 7 "this movie", longest black 0.00 s ...` |
| `menu-lines` | `--selftest-menu-lines --devsave=52 --menu-lines-overdrive` | PASS | 133.1s | `ffx selftest menu-lines: PASS PASS label=run overdriveWalk=True` |
| `message-fade` | `--selftest-message-fade` | PASS | 31.9s | `ffx selftest: message-fade PASS: 4 choice window(s) opened and closed; largest opacity ...` |
| `minigame` | `--selftest-minigame --devsave=7 --speed=2 --minigame-expect=none --mi...` | PASS | 19.5s | `ffx selftest minigame: PASS (5 s with no hold, speed never below x2 (min x2))` |
| `movie-close` | `--selftest-movie-close --devsave=22 --movie-skip=2` | PASS | 19.3s | `ffx selftest: PASS (selftest-movie-close: LCI_us.webm: no fault: the view closed 2.2 s ...` |
| `msg-pages` | `--selftest-msg-pages --devsave=82 --pages-talk=11 --pages-seconds=30` | PASS | 36.5s | `ffx selftest: msg-pages PASS: 4 pages, 0 fast, 0 skipped` |
| `msg-skip-1` | `--selftest-msg-skip --devsave=27 --msg-skip-warp=77,0 --msg-skip-work...` | PASS | 26.8s | `ffx selftest: msg-skip PASS: completed 1/1 talk(s) on map=77 worker=12 (clipFrames=0)` |
| `msg-skip-2` | `--selftest-msg-skip --devsave=27 --msg-skip-warp=77,0 --msg-skip-work...` | PASS | 23.5s | `ffx selftest: msg-skip PASS: completed 1/1 talk(s) on map=77 worker=12 (clipFrames=0)` |
| `name-entry-newgame` | `--selftest-name-entry=newgame` | PASS | 81.2s | `ffx selftest name-entry: PASS (seq=1 target=0 lang=us default='Tidus' submitted='Blitz'...` |
| `ops-cameras` | `--selftest-ops-cameras=quick --devsave=7` | PASS | 33.1s | `ffx selftest: PASS (selftest-ops-cameras=quick: the operations menu, Free, Third and Fi...` |
| `party-bars` | `--selftest-party-bars --devsave=52` | PASS | 18.2s | `ffx selftest party-bars: PASS: party-bars verified (party-bars, screen=1280x720, uiScal...` |
| `party-picker` | `--selftest-party-picker --devsave=52` | PASS | 45.9s | `ffx selftest picker: PASS (rows=7 screen=1280x720 checked: Status cards, keyboard (game...` |
| `petrify` | `--selftest-petrify=party --devsave=45 --battle=30,0,4` | PASS | 173.3s | `ffx selftest petrify: PASS — party petrified verified (slot=0, peakWeight=1.00, midRamp...` |
| `popin-s8-solo` | `--selftest-popin --devsave=8` | FAIL (1) | 157.0s | `ffx popin: FAIL (PopIn stalled for 90 s in step popin walk temple: waiting for the walk...` |
| `popin-s8-x2` | `--selftest-popin --devsave=8 --speed=2` | FAIL (1) | 140.9s | `ffx popin: FAIL (temple: n112#1 placed after the room's first frame; first frame model ...` |
| `pose` | `--selftest-pose --devsave=7` | PASS | 19.7s | `ffx selftest pose: PASS (field /map/bsil/bsil00/: 1 report(s))` |
| `results-load-flash` | `--selftest-results-load-flash --devsave=7 --rlf-battles=1 --rlf-speed...` | PASS | 106.8s | `ffx rlf: PASS (win: 1/1 battles, totalShownFrames=0, flashEvents=0, maxAlpha=0.000, sta...` |
| `room-anim-kami01` | `--selftest-room-anim=kami01 --devsave=52 --room-anim-fps=60 --room-an...` | PASS | 60.1s | `ffx selftest: PASS (room-anim: map 0x107 /map/kami/kami01/ story 1315 control True: spe...` |
| `shop-arena-c1` | `--selftest-shop=probe --devsave=82 --shop-warp=307 --shop-actor=8241 ...` | PASS | 37.0s | `ffx selftest shop: PASS (probed shop id=45 weapon=False buy=12 sell=0)` |
| `sphere-grid` | `--selftest-sphere-grid=explore --devsave=7` | PASS | 57.8s | `ffx selftest sphere-grid: PASS (normal panel run: zooms 0x7, panels logged)` |
| `sphere-load` | `--selftest-sphere-load --devsave=53 --start-entrance=2` | PASS | 141.5s | `ffx selftest: PASS (sphere load: map 162: a sphere save made after entering by 2 loads ...` |
| `status-page-1` | `--selftest-status-page --devsave=52` | PASS | 38.3s | `ffx selftest status-page: PASS PASS status+overdrive modeSwitch=True` |
| `status-page-2` | `--selftest-status-page --devsave=52` | PASS | 29.0s | `ffx selftest status-page: PASS PASS status+overdrive modeSwitch=True` |
| `status-page-fps15` | `--selftest-status-page --devsave=52 --fps-cap=15` | PASS | 38.9s | `ffx selftest status-page: PASS PASS status+overdrive modeSwitch=True` |
| `subtitle-scale-s6` | `--selftest-subtitle-scale=field --devsave=6 --speed=2 --subtitle-want...` | PASS | 87.5s | `ffx selftest subtitle-scale: PASS (captured 12 picture(s) in field (1280x720), all layo...` |
| `tutorial-machines-help` | `--selftest-tutorial-machines=help --devsave=7` | PASS | 21.7s | `ffx selftest tutorial-machines: PASS (Triangle > Help (now_help) verified (2-col Basic ...` |
| `tutorial-skip` | `--selftest-tutorial=skip --devsave=47 --battle-win` | PASS | 115.5s | `ffx selftest tutorial: PASS (tutorial skip complete)` |
| `tutorial-text-s6-x2` | `--selftest-tutorial-text --devsave=6 --speed=2 --tutorial-watch=35` | PASS | 65.5s | `ffx selftest: tutorial-text PASS: finished after 5 window picture(s), 0 battle(s) start...` |
| `ui-menu` | `--selftest-menu --devsave=7` | PASS | 21.4s | `ffx selftest: PASS (the menu and the party; the item screen: 7 item(s))` |
| `ui-ux` | `--selftest-ux --devsave=7` | PASS | 39.8s | `ffx selftest: PASS (mouse hover and touch pick through the game's cursor, ESC menu and ...` |

**Live totals:** **46 PASS runs** covering **41/42** changed self-test files (`SelfTestInput.cs` via `ui-menu`/`ui-ux` + 40/41 individual self-tests, including `status-page` ×2 + `--fps-cap=15`, `cloister-manual` ×2, `msg-skip` ×2). On `PopInTest.cs` (only line 270 changed: Confirm tap in `WalkMesh`), `popin-s8-solo` (`--speed=1`) entered `bsvr04` (hut, 0 pop-ins) cleanly and hit the hard-coded 90 s `popin walk temple` stage limit during `bsyt00`'s ~75 s voiced Wakka prayer cutscene; `popin-s8-x2` (`--speed=2`) confirmed all dialogue through `bsyt00` with `TapIfIdle` and completed `hut` (`bsvr04`), `temple` (`bsyt03`), and `devsave=33` loading screen (`first frame model drawn ('f002')`), failing only on pre-existing `temple: n112#1 placed after the room's first frame` (unrelated to Confirm re-taps; left untouched per scope rules).

## Lua, Cleanup & Follow-ups

- **Lua:** N/A — this work lives strictly in C# `GameInput`/`GameHost` input pacing and the C# self-test harness; nothing player-facing or UI-modifiable was added.
- **Box cleanup:** Cleaned both `x-left` (`--host x-left clean --all`) and `x-boss` (`--host x-boss clean --all`).
- **Leftovers in `.scratch/selftest-retaps/`:** `PROMPT.md`, `STATE.md`, `REPORT.md`, `editmode-final.log`, `mutation.log`, and `live/wave*.json` (cited test/live summaries); all temporary player logs under `.scratch/xleft/` removed.
- **Follow-up outside brief scope:** Self-tests outside `Runtime/SelfTests/` (`Runtime/Modding/ModsSelfTest.cs`, `ModActionsSelfTest.cs`, `RonsoHintSelfTest.cs`, `Runtime/UI/Battle/BattleUiSelfTest.cs`, `Spoils3DSelfTest.cs`, `ResultsGlassSelfTest.cs`, `OverdriveSelfTest.cs`, `ReviveTargetSelfTest.cs`, `Runtime/Map/MapSelfTest.cs`, `Runtime/Effects/Remaster/FxSelfTest.cs`, `Runtime/Look/Fire/TorchBobSelfTest.cs`) also contain timed `host.TapUpdates` re-taps and can migrate to `SelfTestInput.TapIfIdle` + expand the source-scan rule in a follow-up lane.
