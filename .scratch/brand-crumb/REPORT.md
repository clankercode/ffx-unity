ready dede340c0

# B495 brand-crumb: report

## What changed

The project's name is stylized now, as the owner asked (2026-12-17): the long
form `FFX|Unity` on the root page of the Esc/Settings menus, the short form
`FFX|U` wherever another breadcrumb follows it.

- `Runtime/UI/ShellChrome.cs`: `ShellHeader.HomeLong = "FFX|Unity"` and
  `ShellHeader.HomeShort = "FFX|U"`. The decision is made inside
  `ShellHeader.Crumbs` (the class, not the callers): the home crumb's text is
  the long form when it is the only crumb, the short form when any crumb
  follows it. Every shell page gets it (Esc menu, Settings, Mods, the Saves
  popup, Rename characters) and no caller can diverge.
- The callers drop the first argument of `Crumbs` (the home crumb is implicit
  now); the link counts and the crumb order are unchanged.
- `Runtime/Setup/SetupFlow.cs`: the setup screen's wordmark shows the long
  form `FFX|Unity`.
- Doc comments that quoted the old crumb text updated: `ShellChrome.cs`,
  `ffxu.uss` (~159), `pc-menu.uss` (~16), `PauseView.cs`, `AnywhereLoadView.cs`,
  `CharacterRenameView.cs`, and the owner check 412 in
  `docs/lanes/OWNER-CHECKS.md`.
- Not touched, as the brief says: the prose sentences ("FFX Unity builds its
  own copies...", the restart messages), `productName`,
  `GameSettings.SandboxMagic` and BuildChecks' desktop file.

## Tests

- `tools/unity.sh check` -> `FFXU compile ok`.
- `tools/unity.sh test EditMode "EscShell|AnywhereLoadPopup|ModActionsView|CharacterRename|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  -> `testcasecount="119" result="Passed" total="119" passed="119" failed="0" inconclusive="0" skipped="0"`.
- `python3 -I tools/check-test-filter.py "EscShell|AnywhereLoadPopup|ModActionsView|CharacterRename|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  -> `check-test-filter: ok ... selects all 4`.

New test (fails before the change, passes after):
`FFXU.Tests.EditMode.EscShellTests.TheHomeCrumbIsTheLongFormAloneAndTheShortFormWithMoreCrumbs`
- the root page shows `FFX|Unity` alone;
- Settings › Graphics shows `FFX|U › Settings › Graphics`;
- clicking the home crumb goes back to the root page, which shows `FFX|Unity`
  again.

The tests that pinned the old text were updated to the new text
(`EscShellTests`, `AnywhereLoadPopupTests`, `CharacterRenameTests`,
`ModActionsViewTests`).

## Live check

`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/brand-crumb tools/xleft.sh --host x-boss run --headless --fresh --timeout 150 -- --selftest-esc-shell --devsave=7 --assume-focus`
-> exit 0, `ffx selftest: PASS (selftest-esc-shell: 15 pictures in .../esc-shell-shots, 5 page(s) skipped, 0 layout fault(s))`.

The crumb lines from the log:

```
ffx esc-shell: home 1920x1080 scale 100 -> shell-home-1920x1080-100.png | screen Home box 1120x540 | crumbs 'FFX|Unity' links 0
ffx esc-shell: saves 1920x1080 scale 100 -> shell-saves-1920x1080-100.png | panel 990x713 | crumbs 'FFX|U › Saves' links 1
ffx esc-shell: features 1920x1080 scale 100 -> shell-features-1920x1080-100.png | screen Features box 1120x540 | crumbs 'FFX|U › Special features' links 1
ffx esc-shell: rename 1920x1080 scale 100 -> shell-rename-1920x1080-100.png | panel 760x408 | crumbs 'FFX|U › Rename characters' links 1
ffx esc-shell: quit 1920x1080 scale 100 -> shell-quit-1920x1080-100.png | screen Quit box 1120x540 | crumbs 'FFX|U › Quit' links 1
ffx esc-shell: settings-display 1920x1080 scale 100 -> shell-settings-display-1920x1080-100.png | screen Options box 1343x683 | crumbs 'FFX|U › Settings › Display' links 2
ffx esc-shell: settings-mods 1920x1080 scale 100 -> shell-settings-mods-1920x1080-100.png | screen Options box 1343x683 | crumbs 'FFX|U › Settings › Mods' links 2
```

(The same at 2520x1080, 1440x1080, 1920x1080 scale 150 and in the Classic
look; 0 layout faults.)

## Cost

No per-frame allocation: the two names are constants, `Crumbs` writes only
when the crumb count or the link count changes, and `Ui.Text` assigns only
when the text differs.

## Follow-ups

- None outstanding. The setup screen's wordmark (`FFX|Unity`) is the long
  form; the owner may want it checked in a build (no picture was taken in
  this lane).
