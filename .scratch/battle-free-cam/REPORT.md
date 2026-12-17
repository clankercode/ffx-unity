ready f45544c1f
Lane B528 (battle-free-cam): F now works in battle whenever the battle camera controls are on, refuses
with a naming toast when they are off, and the battle bar grew a Free button.

Item 1 choice: DROP the separate "Battle free camera" setting (not a default flip). Its only consumer was
BattleFreeAvailable; the battle camera controls already gate everything and the bar is the way back, so a
migrated bool would only have preserved the setting whose off-state caused this bug. `--battle-free-camera=on|off`
still forces a run. Old settings.json files load fine: the field is simply unread (JsonUtility ignores it).

What changed:
- CameraModes: BattleFreeAvailable = controls on && not forced off; refusal toast at the top of
  StepBattleFreeCore ("Free camera in battle needs Settings › Game › Battle camera controls"; only the
  controls-off case names a setting, so a forced-off run gets no toast); ToggleBattleFree() runtime entry
  and ToggleBattleFreeForTest seam, both exactly F's step.
- UserSettings: BattleFreeCamera field + override removed.
- BattleCameraBar: focusable Free button (key cap showing the bound Free key, refreshed on rebind, lit via
  cam-on while battle free is on) whose click calls ToggleFree(); FreeClicks counter for checks.
- OptionsPanel: "Battle free camera" row removed; its description moved onto "Battle camera controls".
- ffxu-battle.uss: .cam-free shrink/focus styles (lit state reuses cam-on in both looks).
- BattleFreeCameraSelfTest: bar Free button steps (lit/unlit shots) after the Auto step.
- CameraNotice.Show is editor-safe (DontDestroyOnLoad only in play mode) + ResetForTest.

Red step (tests first, shown): tests-only tree failed `tools/unity.sh check` compile with CS0117
'CameraModes' does not contain 'RefusalText'/'ToggleBattleFreeForTest', CS0117 'CameraNotice' does not
contain 'ResetForTest', CS1061 'BattleCameraBar' does not contain 'FreeText'/'FreeClicks' (.scratch/battle-free-cam/red-check.log).
EditMode runs on the filter below: run 1 = 112/115 (DontDestroyOnLoad in EditMode, census Parse length,
click delivery); runs 2–3 = 114/115 (click only); run 4 = 115/115, and the same filter on the merged tree
(run 5, after merging ffxu-dev) = 115/115 PASS (unity-EditMode.BGXpXxAG.xml).

Verification: `python3 -I tools/check-test-filter.py "<filter>"` ok (selects all 3 touched classes);
`tools/unity.sh test EditMode "<filter>"` 115/115 PASS on the merged tree. Filter: FreeCameraKeysTests|
BattleCamerasTests|OptionsPanelDescriptionsTests|BattleMenuListFitTests|LiveLookTests|PauseHoldTakeBackGuard|
FreeCam|CameraSummaryGuard|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests.
Plain `tools/unity.sh check` starved >33 min in the shared build lock and was stopped with the lead's OK;
the filtered EditMode runs compile everything, so they stand as the compile gate.
Live: player built (`tools/unity.sh build linux64`, Succeeded 0 errors), three hidden x-boss runs
(`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-free-cam tools/xleft.sh --host x-boss run --headless --fresh
--timeout 180 -- --selftest-battle-free-camera --devsave=7 --battle=6,0,0 --assume-focus --look=...`):
remastered and classic both PASS (including the new bar Free-button steps: present, focusable, lit while
on, camera stays on the second press), and an old-settings run with `--data-dir` holding
`{"BattleCameras":true,"BattleFreeCamera":false}` also PASS (the file loads, the field is unread, F works).
Pictures kept in .scratch/battle-free-cam/live/shots-{rem,cla,old2}/ (bar-free-lit/unlit in both looks;
inspected by me: Free button with F keycap visible, lit state covered by the self-test's class assertion).

Not done / known: the refused-F toast is covered by EditMode wiring tests, not by a live shot (the
self-test forces the controls on); the B497 "other ways into Free hold the battle" decision is untouched
(Ask(Free)/Mode row/--camera=free unchanged). No Lua exposure: this is engine camera/input wiring, so it
stays C#. Follow-ups: none for B528; B497 hold decision remains the owner's call.
Left in .scratch/battle-free-cam: PROMPT.md, filter.txt, red-check.log, green-check.log, editmode*.log,
result XMLs, build.log, live/ (logs, run-live.sh, shots-* pictures cited), REPORT.md.
