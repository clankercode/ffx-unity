# B422 grant-party-window: party S.Lv table in a draggable mod window, and a readable output area

Owner reports, build 198, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16a/reports/2026-12-15_2319_mtgz01/` (Gagazet - Mountain Trail, `mtgz01`): "We should have a nice table representation
   for the party under the grant AP & spheres actions here so it's easy to keep track. for each party member, it
   should show current AP progress to S.Lv and how much is required for next S.Lv and also total levels (both
   available and ever). Maybe a nice 2 column setup would work well, or a checkbox at the top for a \"show party
   status window\" which, when enabled, has a window showing all that info with a titlebar that can be tragged
   around and closed with [X] in top right. Let's use this as an opportunity to improve the UI capabilities of
   plugins and dogfood the kind of quality stuff we can make with lua plugins."
2. `.scratch/owner-2026-12-16a/reports/2026-12-15_2322_mtgz01/` (same room): "the status output for grant S.Lv is truncated. We should use a
   smaller font and a dedicated output area that is scrollable."

## What is known

- The screenshot (2322): Esc › Mods › Grant AP & Spheres; the last action's result line under the list is cut with
  "…" after the third member ("Auron S.Lv 8 → 9 (+21,675 …").
- The mod is `unity/FFXUnity/Assets/StreamingAssets/mods/grant-ap/` (Lua); the page is `Runtime/UI/ModActionsView.cs`
  (B357 mods-ui, B379 mod-toast-fit, B395 small-ui-fixes). B415 grant-spheres (in review, worktree grant-spheres)
  adds sphere grants to the same mod and may take the next mod API number: **start after B415 lands** and merge
  ffxu-dev first.
- Mod API numbers: B421 holds 26, B399 27; B415/B416 take the next ones. Take the next free number when you add API.
- B409 report-drag made the bug report box draggable (`WindowDrag`-like code, "share later" follow-up): reuse or
  share it for mod windows rather than writing a second drag.

## Do

1. **Output area (all mods, not only grant-ap):** an action's result goes to a dedicated scrollable output box on
   the mod's page, smaller font, kept for the last few results, never cut with "…".
2. **Mod windows (Lua API):** a mod can open a floating window with a title bar, drag to move, [X] to close,
   remembered position, and a table widget (columns, right-aligned numbers, per-row colour). Keep it fast (no
   per-frame allocation) and inside the Lua budgets.
3. **grant-ap uses it:** a "Show party status window" checkbox on its page; the window lists each party member: S.Lv
   available, S.Lv ever (total), AP now / AP to next S.Lv (bar), updated live as AP is granted or won in battle.
   Read values from the game's party data (no own bookkeeping).
4. Docs for the new API in the mod API reference; a sample in grant-ap; tests that fail first (output box keeps a
   long result whole; window table layout; drag clamp to the screen).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Mod|Lua|GrantAp|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/grant-party-window`, developer saves only: pictures of the page
  with a long result, the window open (dragged, then closed and reopened in place) at 16:9 85% and 150%.

Runner: Opus high (UI + Lua API), after B415 lands.
