# B495 brand-crumb: "FFX|Unity" at the menu's root, "FFX|U" when more crumbs follow

Owner request (2026-12-17, in chat, with a screenshot of Esc › Settings › Graphics showing "FFX Unity › Settings ›
Graphics"): "the styalization of the project name should be `FFX|Unity` in long form, and `FFX|U` in short form. On
the esc/settings menu pages, it should show the long form on the main/root page, and the short form whenever there are
other breadcrumbs."

## What is known

- The first crumb is `ShellHeader.Home = "FFX Unity"` (Runtime/UI/ShellChrome.cs ~140); `ShellHeader.Crumbs(links, a,
  b, c, d)` writes the crumbs. Callers pass `ShellHeader.Home` as `a`: PauseView.PresentShell (~1494),
  AnywhereLoadView (~559), CharacterRenameView (~77).
- Tests that pin the text: EscShellTests (55-65), AnywhereLoadPopupTests (295-315), ModActionsViewTests (285-295).

## Do

1. In ShellChrome.cs, two names: `HomeLong = "FFX|Unity"` and `HomeShort = "FFX|U"`. The first crumb shows the long
   form when it is the only crumb and the short form when any crumb follows. Decide this inside `Crumbs` (the class,
   not each caller), so every shell page (Esc menu, Settings, Mods, Saves popup, Rename) gets it. Callers keep passing
   `ShellHeader.Home` (keep `Home` as the long form) or drop the argument; your call, keep it simple.
2. No per-frame allocation: `Crumbs` already writes only on change; the two strings are constants.
3. The setup screen's wordmark (Runtime/Setup/SetupFlow.cs ~140, `new Label("FFX Unity")`) shows the long form
   "FFX|Unity".
4. Do NOT change prose sentences ("FFX Unity builds its own copies...", restart messages), `productName`,
   `GameSettings.SandboxMagic`, or BuildChecks' desktop file: those name the program, and the product name sets the
   data folder path.
5. Update the tests above to the new text, and add a test that fails first: root page = "FFX|Unity" alone; Settings ›
   Graphics = "FFX|U › Settings › Graphics"; going back to the root page shows the long form again.
6. Update doc comments that quote "FFX Unity › ..." in ShellChrome.cs, ffxu.uss (~159), pc-menu.uss (~16).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "EscShell|AnywhereLoadPopup|ModActionsView|CharacterRename|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (+ any class you touch), and `python3 -I tools/check-test-filter.py` on that filter.
- Live: `tools/xleft.sh --host x-boss run --headless --fresh --timeout 150 -- --selftest-esc-shell --devsave=7
  --assume-focus` (see EscShellSelfTest.cs for its exact flag) PASS; quote its crumb lines from the log. No pictures
  needed (you can't read them); the lead will look at one.
