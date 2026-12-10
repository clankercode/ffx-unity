review esc-movie: land with follow-ups
28097a42

Reviewer: Sonnet medium. Merge state: ffxu-dev had not moved past the lane's merge (0 commits behind).

## Findings
1. `tools/repeat-run.sh:~92` (fixed, 28097a42): `--player SHA` compared case-sensitively, but the log's build line is
   lower-case hex. `--player 9223792D` would stop a correct batch as "another player". Now compares lower-cased;
   test case 7a added in `tools/tests/test_repeat_run.sh`.
2. Focus (no bug found). `GameHost.Focused` is the one source: BackgroundPower.cs:367, FfxuKeys.cs:666, Ui.cs:421, MapView,
   PauseView, TestHelper all read `host.Focused`. `SettleFocus` only regains on a keyboard press proven this frame
   (B42's rule, moved earlier), so keys typed in another app cannot reach the window; no-key frames stay unfocused.
   `_settingFocus` stops re-entry while `FocusChanged` is told. `--assume-focus` still wins inside `SetFocused`.
   B20/B34/B61/B69/B81 read the same flag, and their tests pass (see checks).
3. Order inside `Update`: `GameHost` is `DefaultExecutionOrder(-1000)`; any earlier reader goes through the property and
   settles the same frame, so the order cannot matter. `SettleFocus` is first before `ReadOpenInput`.
4. `DevicesIgnoreFocus` runs only when an arg is `--selftest*`; the setting is process-wide in a test-only process and
   never set in a normal run (the existing `EnsureKeyboard`/`EnsurePad` already did the same). Not restored on abort:
   harmless, the process ends.
5. `--focus-drop` only acts in `SelfTestInput.Press`, behind `GameSettings.Flag`; no effect without it.
   `repeat-run.sh` never uses pgrep/kill; it runs xleft.sh in the foreground, one run at a time.
6. Cost: the per-frame read is a bool when focused; unfocused it adds `Keyboard.current.anyKey.wasPressedThisFrame`
   (no allocation, no LINQ, no closure; the test hook is a null static check). Judged from code, not measured on a player.

## Checks
- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test EditMode "Pause|GameInput|Media|CutsceneSkip|FfxuKeys|FocusAudio|BackgroundPower|WindowFocus"`:
  178 total, 178 passed, 0 failed.
- `tools/tests/test_repeat_run.sh`: PASS (before and after the fix).
- No runtime code changed by the review, so no new x-left run or sweep; the lane's own runs stand
  (`--focus-drop` hook-only 6/6 fail, fixed 9/9 pass; 20 natural pass).

## Owner check
Switch to another window and back, then press Esc once during a movie or cutscene: the PC menu opens on the first press.
Also: with the window unfocused, keys typed in another app must not move the game.

## Follow-ups
- Cost not measured on a player (code review only); a bench with the window unfocused would close it.
- `SelfTestInput.DevicesIgnoreFocus` is not restored after an aborted self-test (no effect in practice).
