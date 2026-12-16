# B454 scrollto-safe: no ScrollTo on a row a rebuild removed

Found by the lead in the owner's build 208 Player.log (read for the F4 auto-battle report, 2026-12-16): five
`ArgumentException: Cannot scroll to a VisualElement that's not a child of the ScrollView content-container` from
`ModActionsView.Tick`.

## What is known

- `ModActionsView.Move` keeps the picked row for one more `ScrollTo` on the next frame (lane B415: rows built this
  frame have no layout yet). The next `Tick` first calls `Rebuild(false)` when `ModActions.Version` changed, which
  replaces the rows, and then scrolls to the kept one, which is no longer in the list.
- The same shape is open at 13 other `ScrollTo` calls (launcher, test helper, room graph, operations menu, mod logs,
  options panel, name entry, rename, setup): each scrolls to an element held in a field or list.

## Do

- One shared guard: `SafeScroll.ScrollToIfChild` (does nothing when the element is no longer inside the scroll's
  content, or the scroll is not on a panel, where UI Toolkit throws a null reference). Every runtime `ScrollTo` goes
  through it.
- Tests: the bare call throws on a removed row (proves the guard is needed); the guard skips it, a null row and a
  null scroll; a nested row counts as inside; a scroll off any panel is skipped, not thrown; no runtime file calls
  `ScrollTo` directly.

## Result (lead, 2026-12-16)

- Compile ok; the filter above 77/77 (`.scratch/unity-EditMode.q1JDm6ZM.xml`). First run 75/76: a ScrollTo on a
  panel-less scroll threw a NullReferenceException, so the guard now checks the panel too.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SafeScrollTests|ModActionsViewTests|OptionsPanel|NameEntry|CharacterRename|OperationsMenu"`.
