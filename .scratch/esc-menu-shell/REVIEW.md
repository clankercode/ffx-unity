land with follow-ups
reviewed head 413529351

# B453 esc-menu-shell: independent review (Opus, high)

Lane ready at 4e9e3fa41. I merged ffxu-dev (95478cc21), made two fix commits on top, and ran the checks on 413529351.

## Merge

- `ffxu-dev` merged in 95478cc21. Conflicts:
  - ModActionsView.cs (2 hunks) and pc-menu.uss.
  - Kept B446's mouse-only `PointerMoveEvent` button hover, `PointButton`/`HoverRow`, and the fixed
    `.pc-mods-description` (44 px) and `.pc-mods-note` (22 px) boxes. Dropped the `.pc-mod-nav` rules, since the bar is gone.
- B446's test `TheListKeepsItsHeightWhateverTheDescriptionAndTheStatusLineSay` used the removed nav bar (`NavButtonsForTest`,
  `HoverNavForTest`, `OnNav`; 18 CS errors). I adapted it to anchor on the status line (`NoteElementForTest`). It still checks
  that the list and status line keep their place for every row and for a long status line. Only the "hover the bar" loop went,
  along with the bar.

## Findings

1. **Bug (fixed, 413529351): the shell's Back and the Settings crumb left a Controls key capture running.**
   - Esc stops a capture through `OptionsPanel.CaptureBinding(cancel)`.
   - The shell's Back button, its Back badge and the "Settings" crumb went through `OptionsPanel.Back()` instead. That leaves
     `_binding` set: the page left its rows, but `Editing` stayed true, so every later key or pad press went to
     `CaptureBinding` and the menu ignored them until Esc.
   - Fix: `ShellBack` cancels a capture first and stops there (as Esc does). `CrumbClicked` (Options) cancels before leaving
     the rows.
   - Tests in `EscShellTests` failed before the fix (`Editing` stayed true): `TheShellsBackDuringAKeyCaptureStopsTheCaptureAsEscDoes`
     and `TheSettingsCrumbDuringAKeyCaptureStopsTheCapture`.
2. **Lost guard (restored, 97436a4a9): `TheMouseBackButtonLeavesEveryModsPage`.**
   - The lane deleted it with the B435 bar tests.
   - It was the only test that drives mouse button 4 through `PollOpenKeysForTest` on every Mods level (list → Home;
     actions, filter results and logs → list). The kept filter-box mouse-back test covers only the text field.
   - Restored as it was. It passes on the lane code; this is a guard, not a fix.
3. Other removed tests (B435 Back/Resume bar: hover, press, focus and the `Leave`/`Resume` nav) guarded the bar itself, which
   the owner asked to replace with the shell. The behaviour they protected (Back from every level, close from every level, pad
   Start closes) is now guarded by `EveryModsPageGoesBackAndClosesFromTheShell`, `AnEmptyModsPageStillGoesBack`,
   `ThePadsStartClosesTheMenuFromTheModsPage` and the restored mouse test. ModLogsView's removed helpers (`InnerPointer`,
   `OuterFocus`, `OnLastLine`, `SelectLastLine`, `Refresh`) fed only the bar; no caller is left.
4. Input routing, read and checked by the tests:
   - Esc, pad East and mouse back go back one level. Modal checks: Rename's modal returns early and `_options.Editing`
     captures before routing, so one press never goes back two levels.
   - Start (pad bit 16) and View close the menu from any page. Saves refuses while a save or load is busy.
   - Back is hidden at Home (live: `links 0`, `ShowBack(false)`).
   - Closing hands keys back through `CapturePcMenu(false)`, so held keys and pads stay blocked until released; no press
     leaks to the game.
   - The TR buttons and BL badges call the same handlers as their keys (`ShellBack`, `ShellConfirm`, `ShellFilter`).
   - Rename and NameEntry keep their text fields' Esc and Backspace: PauseView returns early while the rename modal is open,
     and NameEntry's Start = Confirm stays inside its own view.
   - Focus after Back: `LeaveToHome` puts the cursor on the section left; Mods `Back` returns to the mods list row.
5. Noted, not changed: `ShellBack` doesn't check `_pending` (Change-parameters request on its way), but `CrumbClicked`
   does. This matches the keyboard Esc path (`Back()` ignores `_pending` too, and keeps the note while one is pending), so
   it isn't a regression.

## Layout

I read the stills in `.scratch/esc-menu-shell/stills/after/` (mods, settings-mods, home at 1920 / 1440 / 2520, 150 %,
saves, rename):

- corners rounded, no overlap or clipping;
- the 150 % crumbs wrap cleanly;
- "Go to" shows at 4:3 and on Mods, and is hidden at 21:9 and at Home;
- the badges read right in Saves and Rename.

Live `--selftest-esc-shell` on x-left (devsave 7, merged build): **PASS**, 20 pictures, 0 layout faults at 16:9, 21:9, 4:3,
UI 150 % and Classic, and 0 exception lines.

## Cost (x-left, `--selftest-pc-menu-bench --exclusive`, two runs each; before = build 212 key-badges, after = merged lane)

| phase | before r1 / r2 | after r1 / r2 |
|---|---|---|
| closed_paused (300 f): Boehm B, ui ms mean | 53776, 0.035 / 53776, 0.034 | 53776, 0.034 / 53776, 0.034 |
| idle_cold / idle_warm heap growth | 0 / 0 | 0 / 0 |
| open_cold work0 / work1 ms | 9.80 / 5.68, 9.72 / 4.80 | 9.97 / 8.72, 9.79 / 5.19 |
| open_warm work0 / work1 ms | 6.18 / 3.26, 9.85 / 3.27 | 6.71 / 7.28, 6.02 / 3.27 |
| open_scaled gate | pass, fail | fail, pass |
| navigate_home B/press | 0 | 0 |
| navigate_settings heap B/frame | 13134 / 14663 | 15223 / 13011 |

- The closed menu costs nothing new: the same Boehm bytes and UI ms, and no heap growth.
- Idle open adds no per-frame work. The shell's open `Tick` only compares (`FitGoto` and the crumbs' `Ui.Text` write on a
  change), 0 B/frame.
- The open_* gates flip between pass and fail on both builds (before r2 failed warm and scaled, after r2 passed them). Cold
  work0 is 9.7-10.0 ms in all four runs, so the cold gate's failure comes before this lane, as it says.
- navigate_settings allocations are the Settings page's own and spread the same on both builds.

## Checks (on 413529351)

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "PauseView|PauseMenu|ModActions|Settings|KeyHint|ButtonGlyph|EscShell|AnywhereLoad|
  CharacterRename|NameEntry|GameStopped|Cloister|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|
  AllocationWindowsRuleTests|TextCoreTestFonts"`: 398 total, 397 passed, 0 failed, 1 skipped
  (`ASettingsChangeThatKeepsTheVariantIsSyncedOnce`, skipped by design).
- Before the fix: `EscShellTests` 3 passed, 2 failed (the new tests). After: `EscShellTests|ModActionsViewTests|FfxuKeysTests` 61/61.
- Live (x-left, developer save 7 only): `--selftest-esc-shell` PASS; bench as above.
- Run folders: x-left `/data/shared/ffxu-runs/esc-menu-shell-review` removed; nothing on x-boss.

## Follow-ups (not blocking)

- `ShellBack` during a pending Change-parameters request: matches Esc today. If either should wait for the request, do both
  in one place (`Back()`).
- The pc-menu bench's open_* gates are noisy enough on x-left to flip between runs on the same build. They need a median
  over several opens before they can gate anything.
- The player for the live runs was built from the merge (95478cc21), before the capture fix. That fix touches only the
  clickable Back during a key capture, and EditMode covers it.

## Owner check text

> Esc menu shell (B453): open the Esc menu.
>
> - Top left shows where you are ("FFX Unity › Settings › Display"). The higher levels are links; click "Settings" or
>   "FFX Unity" to go back up.
> - Top right has ← Back (hidden at the top page) and × Close.
> - The bottom left shows your keys as badges; the ones that do something can be clicked.
> - Check Esc, the pad's B/○, the mouse back button and Start: each goes back one level or closes the menu, on every page
>   (Mods, a mod's actions, filter, logs, Settings, Saves, Rename).
> - In Settings › Controls, start rebinding a key, then click ← Back: the rebinding stops and the page answers keys again.
> - On a 4:3 window, "Go to" appears in the left column.

## Pictures for the lead

- Stills: `.scratch/esc-menu-shell/stills/{before,after,dropped}/` (after: 20 PNGs, page × size × scale × look).
- Gallery: http://x-boss:10435/ffxu/esc-menu-shell/index.html
- Bench and self-test logs: `.scratch/esc-menu-shell/review/` and `.scratch/xleft/20261216-15*.log`.
