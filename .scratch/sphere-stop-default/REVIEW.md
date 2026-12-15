land with follow-ups
reviewed head 670ee65ce

# Review of lane B398 sphere-stop-default (glm-5.4, medium)

Lane head as the implementer left it: e146e207b (the work is 20345e32f). This review added, on
`lane/sphere-stop-default`: d86a946b6 (merge of ffxu-dev at c07eeb759: clean, no conflict, none of the lane's files
changed under it), 670ee65ce (two tests and a comment; no behaviour change), then this file. Logs and result XMLs are
`.scratch/sphere-stop-default/rv-red.log`, `rv-green.log` and the `unity-EditMode.*.xml` files they name (untracked).

## Findings

No defect in the lane's behaviour was found. What was checked:

1. **The move, by reading `UserSettings.Load`.** The version is set to 0 before `FromJsonOverwrite`, so a file without
   the field stays at 0 and a file that has it takes its value. The five cases:
   - a fresh start (no settings.json): the field's initialiser, On, version 1;
   - an old file with Off and no version: 0, so On once, and version 1;
   - an old file with On and no version: On, version 1 (the pick and the new default agree);
   - an old file with no such field (saved before B388): the initialiser's On stays, version 1;
   - a file at version 1 with Off: the JSON sets 1, no move, Off stays.
   The legacy `ui-settings.json` path keeps the fresh object (On, version 1) and its `Save` writes `settings.json`.
   `Save` is `JsonUtility.ToJson(this, true)`, so every file written from now on has the version. The load itself
   does not write: a moved file is written at the player's next save, and until then it moves again on every launch,
   to the same On. An Off picked afterwards is saved with version 1 and stays from the next launch.
2. **Nothing else reads the old default.** The setting has one reader, `SphereGridView.StopBeforeSkipSetting`; the
   preview plan it builds is the plan that `Move & Sweep` and the pad's Square execute, so the sweep follows it. The
   planner's own `stopBeforeSkipped = false` default is used only by planner-level callers (tests and the self-test's
   route check), and the self-test's stage 4 sets the checkbox itself (Off for the full-sweep picture, then On for the
   halted one), so the new default changes none of its pictures. No reset list, mod API or second parser of
   settings.json exists (`Load` is the only reader). `WithOverrides` and the view's own
   `--sphere-grid-stop-before-skip` read are untouched. The three tests outside the `SphereGrid*` classes that build a
   view (`AutoInputRunTests`, `FieldMenuPagesTests`, `TriangleHeaderLayoutTests`) do not use the sweep.
3. **The label is not cut off.** By reading: the text is `.sg-insp-checkbox .unity-toggle__text`, 12 px and
   `white-space: nowrap`, inside `.sg-inspector` (`min-width: 300px; max-width: 620px; overflow: hidden`), whose
   width `SyncInspectorMaxWidth` caps at the lesser of 620 and the dock minus the right panel's reserve. The dock is
   at least 1280 / panel scale wide and the panel scale is 0.8 x the setting, so the tightest case is the top of the
   slider beside the wide panel. The top is 162% (`InterfaceScale.Max`): the brief's "UI scale 2" cannot be set.
   Measured with real layout (the new test below): the label is 223.8 to 242.5 wide and 14.2 to 16.3 tall, in an
   inspector 469.7 to 507.5 wide, and ends 182.5 to 230 short of the inspector's inner edge, in all 32 configurations
   (1280x720, 1920x1080, 1024x768 and 3440x1440; 100% and 162%; Remastered and Classic; panel narrow and wide).
   So the brief's primary label is kept and the fallback is not needed.
4. **The tests fail without the change.** The lane's red run was a compile error (CS1061 on the version field),
   which shows only that its tests cannot run on the old source. This review ran the 7 `StopBeforeSkip` tests with
   the behaviour put back (default Off, no move, old label; the version field kept so that all compiles): 2 passed,
   5 failed, each on an assertion: a fresh object and an old file with Off, "Expected: True but was: False"; a file
   from before the checkbox, the same; the label, "Expected string length 43 but was 26". The fifth failure was the
   new layout test's own control, with three copies of the old label (below). The two that passed do not depend on
   the change (the planner's own test, and the toggle test that sets the checkbox itself). With the change in place
   all 7 pass.
5. **Docs.** `docs/dev-tools.md` has the new label and "on by default since lane B398"; the setting's comment and the
   self-test's stage 4 comment are updated. `OWNER-CHECKS.md` is the lead's (the brief), see the follow-ups.

## Fixes and additions (670ee65ce)

- `SphereGridUpgradeTests.OldSettingsFileStopBeforeSkipOnStaysOnSaveWritesTheVersionAndALegacyFileStartsOn`: the
  cases in 1 that the lane's two tests left out (an old file with On; no field; `Save` writes the version and an Off
  picked after the move stays; the legacy file). Without the change it fails on its no-field assertion.
- `SphereGridLabelLayoutTests.StopBeforeSkipLabelStaysOnOneLineInsideTheInspectorInBothLooksAtEveryScale`: the
  measurement in 3, with a control that lays out eight copies of the label and requires them to run past the
  inspector's edge, so the check cannot pass on a cut-off label. Three copies were not enough: under the old label
  they fitted by 0.04 px, which the red run showed.
- `SphereGridView.cs`, the comment above the checkbox's show rule, named the old label. Now the new one.
- No behaviour was changed, so there was nothing to fix with a failing test first.

## Checks (from the worktree, on the content of 670ee65ce)

- `tools/unity.sh check`: "FFXU compile ok", exit 0 (the editor path: no project-file stamp for the quick one).
- `tools/unity.sh test EditMode "SphereGrid|UserSettings|PcSettings|QuitCodes|SelfTestRetapGuard|FloatSortGuard"`:
  exit 0; `.scratch/unity-EditMode.rHmPsjHY.xml`: total 138, passed 138, failed 0, skipped 0.
- Red run: `.scratch/unity-EditMode.jaHc1Usv.xml`, exit 8, 7 run, 2 passed, 5 failed, as in 4.
- The privacy check is clean after `git add`. No player run (none asked). No Unity re-saved asset appeared.

## Follow-ups (the lead)

1. `docs/lanes/OWNER-CHECKS.md` 348 still says "Stop before a skipped node" and does not say that it is on by
   default. The brief keeps that file with the lead.
2. Optional: one picture of the inspector with a short sweep, to see the new label in a build (the lane ran no
   player; the layout is verified by the real-layout test instead).
3. Known, by the brief's design: an Off picked after B388 landed (build 195) and before this lane is moved to On
   once. Those files hold Off with no version and cannot be told from the old default.
