land with follow-ups
reviewed head bb0bed42381b86e9f58b3ce96d9c12991ea19305

B412 capture-float: independent review (glm-5.4, high). Two fixes, each its own commit with a test that failed first,
and a third commit of tests that were green before and after. ffxu-dev was already in the lane (merge-base is its head),
so there was no merge to commit. API 32 is still this lane's: ffxu-dev is at 31 and holds 33 elsewhere.

## Findings and fixes
1. `ffxu.float_word` outside a battle answered true, queued a word that could never play (a word ends with its battle)
   and made the runtime build a HUD view, about 160 KB, only to drop it. Fix 550d8b862: the arguments are checked
   first, as always (a bad one still stops the mod), then the call answers false before anything is made or queued.
   `WordNumber`'s error now names its call. Fails before:
   `CaptureFloatTests.FloatWordAnswersFalseOutsideBattleAndQueuesNothing` (logged true, true).
2. `ModRuntime` said a HUD group or badge that arrived keeps the words-only view. The code kept it only while that
   group or badge stayed, then threw the view away and made it again for the next. Fix c48535fc0
   (`ModRuntime.HudViewGoes`): once a group or a badge has used the view it is a view like any other's and stays.
   Fails before: `ModHudFloatWordTests.AHudViewMadeForWordsStaysOnceAGroupOrABadgeHasUsedIt` (the view went).
3. bb0bed423: tests for what the review checked, green before and after the two fixes.

## What was checked
- Sandbox: argument types; text 1 to 16 printable ASCII; unknown style, anchor and colour; a bad battler index; the UI
  budget (the 301st call in a frame stops the mod and `pcall` cannot catch it); 16 words waiting at once, so false
  when other mods hold every place; 6 per mod; a reload mid-float (the old word ends on the next frame and the new
  mod floats its own). A dead or absent battler: the call cannot see one (a dying fiend is still drawn), so it queues
  the word and the view drops it if the battler is not on screen when it arrives.
- Budgets: the lane's window measures 120 frames from the word's first frame, its start included: 0 B. Added: a
  whole 0.2 s word from its start past its end on a warm view, 0 B; a word whose battler vanishes mid-play, 0 B, and
  it holds its place. The first word on a new view took 160,464 B once (161,232 B on a second view).
- OVERKILL: by reading, the same float operations and the same `PlaceLabel` arguments as ffxu-dev. New pin: with
  ffxu-dev's em table every gap between letters is em times A plus B (1.0 s after the kill: 18.8 px to the em,
  tracking 4.62 px; 1.6 s: 19.6 px, 5.25 px). The boss-bar look and timing tests pass. Not run: a side-by-side on
  an ffxu-dev build.
- Capture rule: a word needs a rising arena count for a tracked fiend (seen twice). Flee, Bribe, a removal like
  Banish or Zanmato, a kill without a Capture weapon: no count moves, nothing is said. A fiend that left another
  way waits, and a later capture of its row is said over the fiend that just died. Multi-part: a part without a row
  is never badged, and the tracked part is said once. Two on one hit: two kinds give two words; one kind gives as
  many as the arena took (one slot left: one word).

## Checks
- Native: not changed by the review, and the lane changed no native file after its last rebuild (the installed plug-in
  equals the built one, rev 3cbbf9bae). clippy, test, build and install not run.
- `tools/unity.sh check`: OK, three times.
- EditMode before the fixes, the three test classes: 74 run, 72 passed, 2 failed, and the 2 are the two fix tests
  (review/before2.xml).
- EditMode after, the same three: 74 of 74, 0 inconclusive (review/after.xml).
- EditMode, the brief's filter plus `CaptureFloat|ModHudFloatWord|Modding|ModHud|BossBar`: 419 of 419, 0 failed,
  0 skipped (review/full.xml).
- Live, x-boss hidden, player built from bb0bed423, developer save 7, battle 3,0,0. Both PASS:
  - ring capture: capture ok (2 enemies, 2 arena fiends, 2 labels): battle=True known=True ready=True members=[0,4,-1] weapons=[True,True,False] enemies=[#21(arena=59,captures=1,dead=False,row=no)] shown=0 | kill: 1 dead (20); CAPTURED words started 1, dropped 0; arena row 59: 0 -> 1; 1 attack(s), 2 confirms)
  - no Capture weapon: no-capture ok (2 enemies, 2 arena fiends, 0 labels): battle=True known=True ready=False members=[0,4,-1] weapons=[False,False,False] enemies=[#21(arena=59,captures=0,dead=False,row=no)] shown=0 | kill: 1 dead (20); CAPTURED words started 0, dropped 0; are
  Player logs were in `.scratch/xleft/` (removed with the run folders); the wrappers' output is in
  `review/logs/live-xboss-ring.out` and `-nocapture.out`.
- The two fix commits were not compiled on their own: the head was (its tree is the one every check ran on).
- Not run: the net style live (the lane ran it and the review changed nothing in it), other fiends, `--capture-cost`.

## Follow-ups
- The UI budget's limit message names every budgeted call `ffxu.ui.<name>` (`ffxu.ui.float_word`, `ffxu.ui.draw.group`):
  older than this lane and class-wide (`UiCall` in `ModHost.Api2.cs`).
- Eight live word slots are shared by all mods. When all are taken, a mod with fewer than 6 live words takes the
  oldest of any mod's (`StartWord` in `ModHudView.FloatWords.cs`), so a flooding mod can end another mod's word
  early. A one-line change (its own oldest first) and a test with two mods.
- A captured reinforcement seen only once is not said, and an older death of the same row that waits can then get
  the word (cosmetic, rare).
- A dying fiend is never read dead before it leaves the arena's list; the native side could report a capture
  outright (the lane's own follow-up).
- The lane's own run folders under the shared runs directory (`capture-float`, on x-boss and on x-left) are not
  this review's and were left. This review's (`capture-float-review`) are removed on both boxes.
