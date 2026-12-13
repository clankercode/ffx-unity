ready b41e50bce

# B306 cloister-followups: report

Base `3c30b6783`, four code commits; the fourth is outside the brief, but its live check needs it.

## Items

1. **Status page focus leak: `d556b42db`.** `FfxuKeys.DisableFocusRecursive(colRightScroll)`. Test
   `StatusOverdrivePageTests.StatusPageHasNoFocusableControlUnderItsRightColumnOrAnywhereElse`: red without the call.
2. **Dev-only self-tests: `af7aa8b67`.** Both `Install()` methods return unless `BuildFlavor.IsDev`. No EditMode test
   (the gate runs at player start).
3. **Settle loop: `f236182f8`.** Lines 807-813 counted no frames. The loop now waits for control in the room it entered,
   handling name entry, a battle win, results and plain dialogue; it fails after 90 s behind the first three or 60 s
   otherwise, naming what it was behind. No EditMode test (live state). Live:
   `--selftest-cloister=prize --devsave=58 --cloister-walk=239` PASS.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` three times. `tools/unity.sh test EditMode "StatusPage|Cloister|FieldMenu"`:
  62/62, then 63/63 twice. `tools/unity.sh build linux64`: `Succeeded (0 errors)` three times, the last on
  the final tree.
- `--selftest-cloister-manual --devsave=7 --assume-focus --mute`, hidden focusable controls at field-ready. Before:
  release 163's and 164's players FAIL with 8; items 1-3 FAIL with 4. After: x-left PASS (build of `4e83017bf`, same
  code); x-boss hidden PASS on the retry (`hiddenFocus=0, layoutWarnings=0` both). The first x-boss run passed the
  focus check, then FAILed `timed out warping to Kilika`: it ends seconds before its 180 s deadline on both boxes.

## Outside the brief (`b41e50bce`)

B289's `ArenaPage.cs:199` ScrollView kept the last four controls. One call beside it, plus
`FieldMenuPagesTests.NoFieldMenuPageKeepsAControlThatCanTakeFocus`, which builds every `IFieldMenuPage` and names the
page: red with only `ArenaPage` before.

Same-class ScrollViews, read not run; none is focusable at field-ready (0 unexpected hidden controls, both boxes):
- `SetupFlow.cs:141`: first-run flow, not in the tree under `--devsave=7`.
- `KernelEditorView.cs:441`: built when the editor opens from the launcher.
- `RoomGraphView.cs:1926`: F7's details pane; its layer is removed on close.
- `StateOverlay.cs:322`: made at the first F9, inactive while closed.

## Seen, not changed

- Eight self-test classes call `RequestBattleWin()` with no `BuildFlavor.IsDev` in their file: EnemyEditor,
  AbilitiesPage, CutsceneSmooth, ItemsPage, PartyBars, PartyPicker, Pose, BattleMenuUx.
- The battle/results block is in `ReachAndSave` three times.

## Not run

A walk with a battle, results or name entry after a transition; a release-flavour player; the full EditMode suite.

## Waits and leftovers

`.scratch/build-waits/cloister-followups.md`: build lock held 10 min 51 s over 11 jobs, waits 4 min 52 s;
ffx-multiplayer's hold: about 9 min. Left in `.scratch`: `cloister-followups/`, `xleft/`,
five `unity-EditMode.*.xml`, three `unity-CompileAll.log.*`, three `unity-BuildLinux64.log.*`. Both boxes cleaned.
