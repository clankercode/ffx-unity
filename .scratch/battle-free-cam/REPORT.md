ready 21a85b524
Lane B528 (battle-free-cam): F now works in battle whenever the battle camera controls are on, refuses
with a naming toast when they are off, and the battle bar grew a Free button. Re-ready after the lead's
4 picture fixes; the settings drop and refusal toast are unchanged.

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
- BattleCameraBar: focusable Free button (label child beside the bound-key cap, refreshed on rebind, lit
  via cam-on while battle free is on) whose click calls ToggleFree(); FreeClicks counter for checks.
  Lit bar name shortened to "Free · Auto to go back" (fix round 2, below).
- OptionsPanel: "Battle free camera" row removed; its description moved onto "Battle camera controls".
- ffxu-battle.uss: .cam-free shrink/focus styles (lit state reuses cam-on in both looks); .cam-name
  min-width 132→104px, margins 10→6px (fix round 1).
- BattleFreeCameraSelfTest: bar Free button steps (lit/unlit shots) after the Auto step.
- CameraNotice.Show is editor-safe (DontDestroyOnLoad only in play mode) + ResetForTest.

Lead fix round 1 (4 picture problems):
1. Unlit shot not unlit. Cause: NOT Auto — Auto hands the camera back fine; `CaptureScreenshot` lands at
   the end of the frame it is called in, and the self-test called ToggleFree in the same frame, so the
   "unlit" PNG captured the re-lit frame. Fix: yield a frame before the shot and assert on the button
   (present, focusable, no cam-on class, Drawn Game, indicator not "Camera · free") before shooting.
2. F cap over "Free" ("F[F]e" at 1280x720). Cause: Button.text plus an appended cap label do not lay out
   as two row items. Fix: a label child beside the cap, exactly like ArrowButton's glyph beside the
   next button's caps; census asserts the cap starts at/after the label's end.
3. Bar over the turn order. Round 1 narrowed .cam-name (132→104px, margins 10→6px) and added a census
   (bar rect vs CTB row rect, both sizes, both looks). Round 2 found the real bound: the "now" row's
   .ctb-name tag sits at right RowWidth+8 and protrudes ~66px left of the row's left edge (1280px:
   tag ≈1016, row 1082) — the tag, not the row, is what the lit bar covered. The census now renders the
   bar in its Free state (bare CameraModes wired, static Instance pointed at it — a bare object never
   runs Awake) and compares the bar's right edge against the tag's left edge, measured with a
   ctb-name probe label (longest-name text via MeasureTextSize). The lit bar name was shortened to
   "Free · Auto to go back". Honest census accounting: in LayoutHost the bar lays out narrower than in
   the player, so the census passed pre-fix in every round (round 1 vs row bound 115/115; round 2 red
   run failed only on the new wiring assert, 114/115; tag-bound run 115/115 pre-fix) — the live stills
   below are the issue-3 evidence, not a census red.
4. Stills at 2738x1338 UI scale 85%, both looks, lit+unlit, plus 1280x720 rechecks; crops zoomed and
   inspected by me (below).

Red step (tests first, shown): tests-only tree failed `tools/unity.sh check` compile with CS0117
'CameraModes' does not contain 'RefusalText'/'ToggleBattleFreeForTest', CS0117 'CameraNotice' does not
contain 'ResetForTest', CS1061 'BattleCameraBar' does not contain 'FreeText'/'FreeClicks'
(.scratch/battle-free-cam/red-check.log). EditMode runs on the filter below: initial runs 112/115,
114/115, then 115/115; fix round 1 red 114/115 (editmode-fix-red.log), green 115/115; merged 115/115;
fix round 2: wiring red 114/115 (editmode-fix2-red2), tag-bound "red" run 115/115 pre-fix (honest:
LayoutHost does not reproduce, see item 3), green 115/115 (editmode-fix2-green.xml), merged-tree
115/115 (editmode-fix2-merged.xml). The last ffxu-dev merge (21a85b524, docs + one test file) landed
after that run; no lane code changed in it, and the filter would need a rerun only if the lead wants
one on the final head.

Verification: `python3 -I tools/check-test-filter.py "<filter>"` ok (selects all 3 touched classes);
`tools/unity.sh test EditMode "<filter>"` 115/115 PASS. Filter: FreeCameraKeysTests|BattleCamerasTests|
OptionsPanelDescriptionsTests|BattleMenuListFitTests|LiveLookTests|PauseHoldTakeBackGuard|FreeCam|
CameraSummaryGuard|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests.
Plain `tools/unity.sh check` starved >33 min in the shared build lock and was stopped with the lead's
OK; the filtered EditMode runs compile everything, so they stand as the compile gate.
Live: player built (`tools/unity.sh build linux64`, Succeeded 0 errors, build3.log). Four hidden
x-boss runs (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-free-cam tools/xleft.sh --host x-boss run
--headless --fresh --timeout 180 -- --selftest-battle-free-camera --devsave=7 --battle=6,0,0
--assume-focus --look=...`): remastered+classic at 2738x1338 with UiScale 0.85 data dir, and both
looks at 1280x720 — all PASS (verdicts in .scratch/xleft/20261218-044229-3707717.log and siblings:
"the bar: Free button present (True), focusable (True), unlit (True)" before ToggleFree, "controls on,
lit (True), Free drawn, battle not held" after). An old-settings run with `--data-dir` holding
`{"BattleCameras":true,"BattleFreeCamera":false}` also PASS (from round 1 live/, unchanged code path).
Pictures in .scratch/battle-free-cam/live2/shots-{big,small}-{rem,cla}/ (bar-free-lit/unlit in both
looks at both sizes), inspected by me as crops: unlit shows badge "Camera · auto", Auto lit, Free
unlit, game camera drawing; lit shows Free lit with "Free [F]" side by side, badge "Camera · free",
and at 1280x720 the "Tidus" tag now fully clear of the bar in both looks (round-1 before-shots kept in
shots-*-before2/ where the lit bar covered the tag).

Not done / known: the refused-F toast is covered by EditMode wiring tests, not by a live shot (the
self-test forces the controls on); the B497 "other ways into Free hold the battle" decision is untouched
(Ask(Free)/Mode row/--camera=free unchanged). The layout census in LayoutHost does not reproduce the
player's bar width, so issue 3 rests on the live stills. No Lua exposure: this is engine camera/input
wiring, so it stays C#. Follow-ups: none for B528; B497 hold decision remains the owner's call.
Left in .scratch/battle-free-cam: PROMPT.md, filter.txt, red-check.log, green-check.log, editmode*.log,
result XMLs, build*.log, live2/ (logs, run-stills.sh, shots-* pictures + before2 round-1 stills cited),
REPORT.md.
