review selftest-fixes: land with follow-ups
5421b8d9

Reviewed `lane/selftest-fixes` at `5421b8d9` (`REPORT.md` `49d0cd3b`; merged docs-only `ffxu-dev` `0f81d758` at `ff67996c`, no conflicts, no code changes). No blocking bugs found; no code commits added.

## Findings by area

1. **`Runtime/GameInput.cs:191,200` (`DroppedTapScan`):** `internal static int DroppedTapScan = -1;` short-circuits `TapUpdates` when `scan == DroppedTapScan`. Only `CutsceneSkipSelfTest` writes it under `--skip-plant-stall` (`:115`), resetting to `-1` in `Finish` (`:700`) and `OnDestroy` (`:99`). In normal play it stays `-1`, which `scan <= 1` already guards against, so player input is unchanged, 0 B GC, and the compare runs only on synthetic `TapUpdates` calls (not per frame in `Poll`). Design note (low): a mutable static test seam on shared `GameInput` is slightly leaky — `RealDataIsolation.cs:189` does not reset it if a future test throws before restoring — and the drop could live on `PauseView`'s `_tapConfirm` + `CutsceneSkipSelfTest.TickNatural` instead. Acceptable as-is given zero runtime cost and avoiding `CutsceneSkip.cs` (B215).
2. **`Runtime/SelfTests/CutsceneSkipSelfTest.cs:149-251` (stall key & holds):**
   - `ProgressKey` (`:149-175`) hashes map, story, `World.Event` (`TextHash`, `:178-184`), control/mapChange/sceneLoading/battle/paused flags, `Menus.MainMask`, and every open message's window/state/mode/flags/choice/picked and full `m.Text` bytes. Both `TextHash` (`string` index loop) and `m.Text` (`byte[]` field index loop) allocate 0 B per frame.
   - `StallMotion` (`:191-195`) mixes `World.EventFrame` only when no message window is open, so long voiced lines without a box, silent pans/walks, and fades keep moving; open untappable windows (voiced lines with a box, timed captions, choices, closing or toast-hidden windows) set `WaitsWithoutATap` (`:203-204`) and are held via `HeldLegitimately` (`:242`) up to 60 s (`MaxHeldSeconds`), alongside room loads and active movies. Battles stop immediately in skip mode (`StopReason.Battle`) and flip `World.Battle` in `ProgressKey`. A stuck waiting plain box (`State == 2`, `Mode & 0x10 != 0`) stays constant and fails at 5.0 s.
   - Minor notes (no fix needed here): `StallMotion`'s `hiddenMessages` parameter (`:191`) is unused; `CheckProgressStall` (`:248`) interpolates `$"{where} to advance"` per frame during the self-test only; in `natural` mode a mid-scene FMV longer than 65 s (`MaxHeldSeconds + 5`) would trip `Held`'s cap.
3. **Removed C# message-skip copy (`Runtime/UI/MessageSkip.cs`, `Tests/EditMode/MsgSkipTests.cs`):** Removing the unused C# copy loses no real coverage. Every removed vector matches `native/ffx-unity-core/src/msg_skip.rs` unit tests: `compute_fast_lock_ticks` (`0/10/30/85/100`, `:1211-1219`), `is_eligible` (Classic, voiced via `voice_active` and `0x2002`, auto-advance/captions/subtitles/dummy, battle, menu/tutorial, choices, number entry, instant `0`, `:1292-1375`), and `Slot::decide_press` (Kilika 85->9 ticks vs 150 ms floor at 1x/4x and consecutive-line double-press guard, `:1378-1440`). Grep across C#, Lua (`Runtime/Modding/`), and docs confirms zero callers of the removed symbols.
4. **Multipart SKIP (`Runtime/UI/Battle/MultipartBattleSelfTest.cs:323-332,794-798,831-839`):** `ScriptedDialogueHoldsTheMenu` requires `worldReady && !commandMenuOpen && HasOpenMessage(s)` (with `!alreadyTargeting` and `s.World.Battle`), sustained for 5 s (`ScriptedDialogueSeconds`). A slow real multipart battle (room load, intro camera, CTB animating, enemy turn without dialogue, or banter beside an open command menu) will not trigger SKIP; Garuda `8,0,4` skips cleanly with exit 0 and no `ffx selftest: PASS` line.
5. **Confirmed B215 follow-up (`Runtime/UI/CutsceneSkip.cs:338,476-491`):** Confirmed. `CutsceneSkip.ProgressKey` hashes `s.World.EventFrame` at `:338` despite its `:332` comment ("never the update counter"), so `StopReason.Stalled` (10 s) cannot fire while the event ticks during a tutorial. `CutsceneSkipTests.TutorialStallStopsSafelyAndProgressRearmsIt` (`:462-498`) missed it because `TutorialGridSnapshot` leaves `EventFrame` at 0. Left untouched (owned by B215).

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (0 errors).
- `tools/unity.sh test EditMode "CutsceneSkip|Multipart|MsgSkip|MessageSkip|SelfTest|GameInput"`: **86/86 passed**, 0 failed, 0 skipped (`CutsceneSkipSelfTestTests` 7, `CutsceneSkipTests` 18, `MultipartBattleSelfTestTests` 2, `MsgSkipTests` 2, `SelfTestInputTests` 31, `SelfTestProgressTests` 18, plus 8 others).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Live hidden runs on `x-boss` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/selftest-fixes-review`, player `49d0cd3b`, 0 log-scan errors):
  - `--devsave=6 --selftest-cutscene-skip`: **PASS**, rc 0 (`map=70 story=113 gil=465 speed=1.5 taps=0 elapsed=9.69s`).
  - `--devsave=7 --selftest-multipart --battle=8,0,4`: **SKIP**, rc 0 (`ffx selftest multipart: SKIP (scripted battle in /btlmap/bsil/bsil05_a/ (8-0-4): message windows stayed open for 5 s with the command menu closed ...)`).
  - `--devsave=7 --selftest-cutscene-skip=choice --choice-worker=7 --skip-trace=0.5 --skip-plant-stall`: **FAIL** as intended, rc 1 (`CutsceneSkip stalled for 5 s in step choice skip phase 2`, key/motion held constant `028c3d165b2046eb` across 44 taps and updates 74->418).
  - `--devsave=7 --selftest-multipart --battle=9,1,0`: **PASS**, rc 0 (Sinspawn Echuilles: 7 CTB avatars, 5 target rows, confirmed hit).
- Sweep: not re-run (no runtime code changed in review; lane's `final2` sweep was 3/3 exact).

## Owner check

Nothing to try.

## Follow-ups

- **B215 (`Runtime/UI/CutsceneSkip.cs:338`):** Remove `s.World.EventFrame` from `CutsceneSkip.ProgressKey` (or gate it on no open window, plus hash message text bytes / `Picked` / `World.Event`) and advance `EventFrame` in `CutsceneSkipTests.TutorialStallStopsSafelyAndProgressRearmsIt` so the 10 s tutorial stall stop actually fires when an event ticks.
- **Test isolation (minor):** Consider adding `GameInput.DroppedTapScan = -1;` to `Tests/EditMode/RealDataIsolation.cs:189` (or moving the drop seam onto `PauseView._tapConfirm`) so a throwing test cannot leak a dropped scan across EditMode tests.
