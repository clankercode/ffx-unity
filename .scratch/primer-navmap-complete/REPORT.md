ready 32fbdce05

## What changed (commit 32fbdce05)

- `unity/FFXUnity/Assets/StreamingAssets/mods/primer-helper/main.lua`: in `draw()`'s NavMap branch (map 382),
  when `guide.count(known) == 26` the mod now calls `sync_menu(known)` (clears the region rows in Esc › Mods),
  `close_window()`, records `last_known`/`last_on_sphere`, and returns — no window on the airship's destination
  screen. One primer learnt while the screen is up (`primers_changed`) closes the open window; a save loaded
  below 26 brings it back folded as before (the redraw guard sees `window_open == false` and redraws). Outside
  the NavMap nothing changed: the pinned window and the compilation sphere still show "All 26 primers known."
  Header comment updated.
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/ModdingApi27Tests.cs`: new test
  `B440NavMapShowsNoWindowOnceAll26PrimersAreKnown` beside the B399 NavMap tests (26/26 on 382 → no window;
  25/26 → back, folded, title "Al Bhed Primers 25/26"; 25 → 26 while on the NavMap → closed; below 26 → back).
  The B399 test's former ending asserted the old behaviour (window titled 26/26 on the NavMap); it now asserts
  the window closes.
- `docs/modding.md`: the primer-helper NavMap paragraph now says no window at 26/26.

## The test that failed first

Before the fix, with the new test in place:
`tools/unity.sh test EditMode "ModdingApi27|Primer|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
→ exit 8, 55 total / 53 passed / **1 failed / 1 skipped**:
`FFXU.Tests.ModdingTests.B440NavMapShowsNoWindowOnceAll26PrimersAreKnown` — "26/26 on the NavMap: no window
Expected: <empty> But was: < <FFXU.Modding.ModWindow> >" (log `.scratch/primer-navmap-complete/test-before.log`,
XML `.scratch/unity-EditMode.s1jrrgUu.xml`).

## After the fix

Same filter plus `NavMap` (the brief's filter does not match the B399 NavMap test names, so the updated B399
test would not have run): exit 0, **58 total / 57 passed / 0 failed / 1 skipped**
(`.scratch/primer-navmap-complete/test-after.log`, XML `.scratch/unity-EditMode.Hg0t22iB.xml`; the skip is the
game-gated `PrimerScanTimeOnTheDeveloperSaves`). `tools/unity.sh check` → "FFXU compile ok", exit 0
(`.scratch/primer-navmap-complete/check.log`). `python3 -I tools/check-privacy.py` → "privacy: clean".

## Notes

- No live run (the brief's checks cover it; nothing exposed to Lua — the change is inside the bundled mod).
- Left in `.scratch/primer-navmap-complete/`: test-before.log, test-after.log, check.log (the cited evidence).
