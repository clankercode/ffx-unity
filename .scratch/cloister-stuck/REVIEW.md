review cloister-stuck: land with follow-ups
3bd49d84

# Review of lane B139 `cloister-stuck` (Opus, high)

I reviewed 399d81f6 (report 14255940). My one fix is 24352c5c. Merging `ffxu-dev` (d490107d, B136 fire-screen, no input
files) made 3bd49d84; REVIEW.md is committed on top of that.

## Findings

1. **High, fixed in 24352c5c: the save screens' Enter and pad South chose nothing.** `AnywhereLoadView.cs:170` called
   `FfxuKeys.DisableFocusRecursive(_list)`, and the helper walks the whole hierarchy. A `ListView` hands its focus to
   its scroll view's `contentContainer`: `BaseVerticalCollectionView` sets `delegatesFocus`, and `Focusable.Focus()` then
   uses `GetFocusDelegate()` (read in the 6000.3 `UnityEngine.UIElementsModule` IL). With that child unfocusable,
   `_list.Focus()` became `SwitchFocus(null)`. So `itemsChosen` (Enter, Space, pad South) never fired on the title's
   Load page or on the save sphere's Save page. Live: `--selftest-saves --selftest-save-input` on 399d81f6 gave
   `FAIL (saves write: Enter did not open confirmation.)` at step 4. Fix: `DisableFocusRecursive` keeps a collection
   view's focus delegate focusable and turns off only its scroll bars. On 24352c5c the same run gave
   `PASS (selection, Enter, mouse, pad South, C, X, Esc and pad East on the owned screen)`. Test:
   `DisableFocusRecursiveKeepsAListViewsFocusDelegate`.
2. **Medium, fixed in 24352c5c: a list scrolled far down got its focus taken every frame.** `ScrollView` scrolls by
   setting `style.translate` on its content (`ScrollView.UpdateContentViewTransform`). `IsElementVisibleOnScreen` read
   any translate of 10000 px or more as an off-screen layer, so `BlurHiddenFocus()` would blur a focused row once a list
   scrolled past 10000 px. The enemy editor's monster list has about 360 rows × 46 px, about 16,500 px. The rule now
   skips the scroll content's translate. A moved-away layer (`OptionsPanel.Move`, `translate(-100000, 0)`) is still
   hidden. Test: `AScrolledFarDownListIsStillOnScreen`.
3. **Checked, no change needed.**
   - **Cost:** `BlurHiddenFocus()` looks only at the focused element of each watched document (3 documents). The walk
     up the parents reads inline styles first and allocates nothing. `IsElementVisibleOnScreen` is never called for
     many elements in a frame.
   - **Fading-in fields:** they are not refused. `SetupFlow` and `LoadingView` set opacity 0, but neither has a text
     field to focus on that frame: SetupFlow's folder field is focused through `schedule.Execute`, after the card is at
     opacity 1. The bug report, name entry, rename box, Atel search and enemy editor all open at full opacity.
   - **Typing still works:** `--selftest-bug-report` PASS (the typed text reached the report). Live checks on name entry
     and the enemy editor were not run; they are follow-ups.
   - **`GameInput.BlockHeld` skipping `OwnKey`:** Escape is never sent to the game (`Poll` skips `OwnKey`s), so no
     press can leak to it. The FFXU side still guards its own held keys through `FfxuKeys.BlockHeld`.
   - **`WithholdPending`:** it is used up inside the same `Poll` loop before the clear, so the operations menu's double
     tap still holds the backslash back until it is released (`OperationsMenu.cs:113`).
   - **Covering every hidden view:** layers moved by translate (`PauseView`, `OptionsPanel`, `BattleHudView`,
     `BattleEndView`, `LookToast`, `PcMenuBackdrop`, `FieldMenuBackdrop`, `BugReports`) and views hidden by
     `display:none` (`Ui.Show`) all live in the watched `Ui` document, so the panel-wide rule covers them with no
     per-view code. The developer panel and `SetupFlow` documents are watched too. `ModPanels` and `ModWindows` hold no
     focusables.
   - **IL2CPP:** the new paths use no reflection and no generated code.

## Checks

| check | result |
|---|---|
| `tools/unity.sh check` | 399d81f6 `FFXU compile ok`; 3bd49d84 `FFXU compile ok` |
| filtered EditMode `FfxuKeys\|PcMenu\|NameEntry\|BugReport\|Cloister` | 399d81f6: 78/78 |
| filtered EditMode, adding `Save` | 24352c5c: 192/192 |
| full EditMode | 3bd49d84: 1988 total, 1980 passed, 0 failed, 8 skipped |
| `--selftest-cloister-manual --devsave=7`, x-boss hidden | 399d81f6 and 24352c5c PASS (`hiddenFocus=0, layoutWarnings=0`) |
| `--selftest-bug-report --devsave=7`, x-boss | 399d81f6 PASS (typed text reached the report) |
| `--selftest-saves --selftest-save-input`, x-boss | 399d81f6 **FAIL** at step 4; 24352c5c PASS |
| bug-report bench, x-left `--exclusive`, 24352c5c | `longest_ms=12.203` (gate 18; 085: 23–24), no heavy frame |
| sweep `7 15 27`, 24352c5c | 3/3 PASS exact; RGB difference median 6.897, worst 9.249 |

Bench detail: mean 4.780, p95 11.358, p99 12.203 ms; render thread 1.198/1.514/1.591 ms; GPU 3.337/5.000/5.805 ms.
GPU during the run: others 0.5% on average, 1.0% at most; shader clock 800–1715 MHz; box CPU 21% on average, 31% at most.

## Follow-ups (not fixed here)

- Add a save-screen key check (`--selftest-save-input`) to this lane's self-test set or to the release checks. The
  lane's own self-tests never opened a save screen, so they missed finding 1.
- Live typing checks for name entry and the enemy editor's search fields after the shared rule (EditMode only so far).
- `DisableFocusRecursive` is broad: any future composite control with a focus delegate (`TextField` is one) would need
  the same care. A per-type list, or the panel rule alone, would be safer than a recursive switch-off.

`.scratch/cloister-stuck/review/` holds the logs cited here. Run folders are cleaned on both boxes.
