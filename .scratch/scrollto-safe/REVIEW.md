land with follow-ups
reviewed head cb845e02b

# B454 scrollto-safe: review (glm54, medium, 2026-12-16)

Lane head fdedd163b, merged with ffxu-dev first (92660693b, clean, no conflicts), review fixes cb845e02b.
Verdict: the guard is right and every call site is safe with it; one site lost behaviour when it skipped, fixed
here; the source scan was narrower and noisier than it looked, fixed here.

## Findings

### 1. ModActionsView.Tick: skipping dropped the re-scroll (fixed)

The only site that keeps an element across frames. Before the lane: the kept row was gone after the Tick's
`Rebuild(false)` and the bare `ScrollTo` threw (owner's build 208, five times). With the lane: skipped, no
exception, but when the row's first scroll had nothing to work with (rows built in the move's own frame: a
section expanded, a filter typed; the B415 case), the selected row stayed out of view for good.

- Red, before the fix (`ModActionsViewTests.ARepublishBeforeTheReScrollStillScrollsTheSelectedRow`,
  `.scratch/scrollto-safe/red2-EditMode.xml`): "the selected row must end inside the viewport: Expected: less
  than or equal to 250.0f But was: 1368.0f".
- Fix (`Runtime/UI/ModActionsView.cs`, Tick): the re-scroll now looks the cursor's row up again each Tick.
  When the Tick itself rebuilt (fresh rows, no layout until the frame's layout pass) it is kept one more Tick
  and then run, once; otherwise it runs on that Tick. A section toggled in the move's own frame (a rebuild
  with no Tick between) is covered by the same lookup. No allocation: `RowElementForTest` indexes.
- Green (`green-EditMode.xml`): the test passes; `AShownActionsPageWithALockedSectionSpendsNothingWhileIdle`
  (move, one Tick, queue cleared, 0 B on 100 idle Ticks) still passes.

The other 13 sites look their element up at call time (a list index, a row object, the event's target), so a
skip there is exactly the case that used to throw: nothing relied on it. `DebugLauncher`, `TestHelper` and
`OperationsMenu` set their shown cursor before the guarded call, so a skipped scroll comes back on the next
move; before the lane that path was an exception in a debug tool's Update.

### 2. The guard's cost

`VisualElement.Contains` walks the parents (no allocation). No call site is unconditional per frame: all are
cursor moves, selection updates, a focus event, or the few frames a mod card animates open. Tick's call runs
on the one Tick after a move (two after a rebuild).

### 3. The source scan (hardened)

- It read `Assets/FFXU/Runtime` only; Modding, Api, Gd, Interop, Game and Editor are assemblies the player
  or the editor compiles too. No bare `ScrollTo` exists there today (grep over all of `Assets`), but one could
  have been added unseen. The scan now reads all of `Assets/FFXU` except `Tests` (858 files, asserted > 800).
- A comment holding `.ScrollTo(` was a false positive: red on a planted tree (`TheScanIgnoresComments`, line 1
  of a two-line file flagged, `red2-EditMode.xml`). Comments are now blanked, line for line; string and char
  literals are kept and never open a comment (a `//` in a URL is text), so a literal holding the call's shape
  is flagged too, loudly, with its line (`TheScanReadsCommentsAsProseAndStringsAsCode`).
- `SafeScroll.cs` was exempt by file name from anywhere; now by path (`OnlyTheGuardItselfMayCallScrollTo`).
- The scan is a function and tests itself on a planted folder tree
  (`TheScanFlagsABareCallOutsideRuntime`). The real-tree test is renamed
  `NoFfxuCodeCallsScrollToDirectly`.
- Not covered: a call whose name and bracket sit on two lines (the scan reads lines). Nobody writes it.

Outside `ScrollView.ScrollTo`: `ListView.ScrollToItem(index)` (the debug editors, AtelView, AnywhereLoadView,
SaveTest) takes an index and cannot hit this exception; `AnywhereLoadView` wraps its call in a try anyway.
`scrollOffset` writes cannot hit it.

## Checks (worktree, after the fixes)

- `tools/unity.sh check`: "FFXU compile ok" (`.scratch/scrollto-safe/check.log`).
- `tools/unity.sh test EditMode "SafeScrollTests|ModActionsViewTests|OptionsPanel|NameEntry|CharacterRename|
  OperationsMenu|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  108/108, 0 failed, 0 skipped (`.scratch/scrollto-safe/green-EditMode.xml`; the lane's filter plus the five
  rule guards RULES names). SafeScrollTests 9, ModActionsViewTests 37.
- Red runs: `.scratch/scrollto-safe/red-EditMode.xml` (first try: the ModActionsView red is real, the scan
  half failed on a regex typo of mine, not counted) and `red2-EditMode.xml` (both reds real, 43/45).
- `python3 -I tools/check-privacy.py` after `git add`: "privacy: clean".
- Lock waits: 0 s on every run but the final check (100 s); holds: the final check 22 s, the final test 77 s.
- Not run: the whole EditMode suite (shared code untouched beyond one view), no player run (no visual change
  beyond a row that now scrolls into view).

Slower than it should have been: three reruns of check and tests were my own doing (a missing overload the
compile check caught, a test expectation wrong twice, an edit script that aborted without writing). The code
under review was never the cause.

## Follow-ups (small, optional)

1. `ModActionsView.Rebuild(false)` keeps the cursor's index but never scrolls it into view: when a republish
   inserts or removes rows above the cursor, the selected row can leave the viewport until the next move.
   Before this lane; the same lookup as fix 1 would do it at the end of a rebuild that kept the cursor.
2. The three list views with a shown-cursor flag (`DebugLauncher`, `TestHelper`, `OperationsMenu`) could
   clear the flag when `ScrollToIfChild` returns false, so a skipped scroll is retried on the next frame
   rather than the next move. Debug tools only; nothing reaches it today.

## Left in `.scratch/`

`.scratch/scrollto-safe/`: this file, `red-EditMode.xml`, `red2-EditMode.xml`, `green-EditMode.xml`,
`red1.log`, `red2.log`, `check.log`, `green.log` (the evidence above). No player, no data folder, nothing on
a box.
