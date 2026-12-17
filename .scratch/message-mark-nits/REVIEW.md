land with follow-ups
reviewed head 094454d94

# B492 message-mark-nits: review (Opus, medium)

Reviewed `git diff ffxu-dev...HEAD` (ffxu-dev 443e955d4 already merged at ebd35e892; no new merge needed).

## 1. Next-page mark phase and texture (4da33e15a): no defect found
- Phase: `ShowMore(true)` sets `_moreAge = 0` and writes the floor only on the hidden→shown edge
  (`show == _moreShown` returns early), so the mark starts at phase 0 where it first shows. `Tick` then adds
  `seconds` (unscaled delta) each frame.
- Page turn under a standing mark: `SetMore(true)` + `ShowMore(true)` is a no-op on an already shown mark, so the age
  runs on (no restart, no blink; test `AMarkFadesInFromItsOwnPhaseWheneverItShows` covers it).
- Window reuse: `HideNow` → `SetMore(false)` → `ShowMore(false)` clears `_moreShown`; the next show restarts at 0.
- Speed changes and pause: the fade is fed `Time.unscaledDeltaTime` (Ui.cs:712), as the clock was before, so it is
  independent of game speed and keeps easing while paused, the same as before the lane. Its only change is the phase
  origin.
- Allocation: `_moreAge` is a double field and the opacity is written only when the 1/64 step changes; nothing
  allocates per frame (the existing `FadingTheMarkThroughAWholeCycleAllocatesNothing` still passes).
- Release: `ReleaseMore` is null-guarded and nulls `_moreTex`; `RetireMore` also drops `_moreKeySet` and the
  background, so a second `Dispose` does nothing and a mark shown after teardown bakes again (no use after release).
  `Ui.OnDestroy` calls `Messages?.Dispose()`, which covers quit and scene teardown. A room change keeps the same
  `Ui`/`MessageView` and its per-window textures (≤ one small texture per window id, re-used); not a leak.

## 2. Frame ring gate (7083ee9e7): no defect found
- Only `GearExchangeSelfTest` reads `LoggedFrames`/`LoggedFrame` (grep). It sets `LogFrames = true` in `Awake`,
  before the battle and results open, and clears it in `Finish`. The results layout reads nothing from the ring.
- `LogFrames` is `internal static`, set only by that self-test (dev-only `--selftest-gear-exchange`) and the EditMode
  test (reset in `finally`). Ring index reset at open (`_frameIndex = 0`) is unchanged.

## 3. tools/check-test-filter.py (41c46a899, 0dcf22793): 2 bugs fixed
Real merges:
- 76f094720 (ui-polish-5) with its brief's filter: exit 1, MISSED `FFXU.Tests.MessagePagesTests` (as required)
  **and** `FFXU.Tests.SettingsChoiceGroupsTests`. The second is a real miss too: ui-polish-5 added 87 lines to it
  (4dcf32899) and its filter left it out. Worth knowing for the lead (see follow-ups).
- 918871823 (sin-clouds-flash) with its brief's filter: exit 0, `FxCaptureCostTests` selected (global namespace);
  `Effect|GameFrames` alone: exit 1.
- This branch, brief's filter: ok, selects 2; without `MessagePages`: FAIL, leaves out MessagePagesTests.
- Census: the tool's class parser over all of `Assets/` finds exactly the 370 EditMode fixtures a full Unity results
  XML lists (0 missing, 0 extra), plus 2 PlayMode classes. No nested test fixtures exist today.
- Filter semantics (`;` values, `!` exclusion, `^name$` exact, regex search on full names, nested-class reach)
  match the lane's in-editor experiments (`filter-exp1/2.log`). Bad regex/unknown base → exit 2, no traceback.
- `-I` safe (stdlib only, no cwd imports), no network; the only writes are the test's TemporaryDirectory.

Fixed (094454d94):
- **The user's git config silently disabled the check.** `diff.noprefix`, `diff.mnemonicPrefix`, `color.diff=always`
  or a non-ASCII test path (`core.quotePath`) change the `+++ b/` line the parser keys on: every file was skipped,
  "no test class gained lines", exit 0, so any filter passed. Its git calls now pin `--no-color --no-ext-diff
  --src-prefix=a/ --dst-prefix=b/ --no-renames`, `core.quotePath=false`, utf-8 decode; `ls-files -z`; a name git
  still quotes is unquoted. Test `test_the_users_diff_settings_do_not_hide_a_changed_class` (red before the fix).
- **PlayMode classes counted against an EditMode filter.** A lane adding a `Tests/PlayMode` test would fail a correct
  EditMode filter (or need to name a class `unity.sh test EditMode` never runs). Only files whose nearest asmdef is
  Editor-only count now. Test `test_play_mode_classes_are_not_counted_against_an_edit_mode_filter` (red before).
- Renames: with `--no-renames` a moved test file counts as new (its class must be in the filter): stricter and
  intended; a pure rename used to count as nothing changed. docs/dev-tools.md updated (18 tests, these rules).

## 4. Checks (on 0dcf22793 + review tree, review fix is Python/docs only)
- `tools/unity.sh check`: `FFXU compile ok`, exit 0.
- `tools/unity.sh test EditMode "MessagePages|MessageView|BattleEnd|Results|QuitCodes|FloatSortGuard|
  AllocationWindowsRuleTests|UiOrderTests|SelfTestRetapGuard|TextCoreTestFonts"`: 284/284 passed, 0 failed,
  0 skipped (`review-EditMode.xml`, `review-test.log`).
- `python3 -I tools/tests/test_check_test_filter.py`: 18/18 OK (16 before + 2 new).
- No live run: no fix touches drawing (the lane's own live gear-exchange PASS stands).

## Follow-ups
- ui-polish-5's `SettingsChoiceGroupsTests` (+87 lines in 4dcf32899) were never run by its lane filter; they ran in
  full-suite post-lands only. Low risk, but the tool caught a second real miss.
- Wire the check into the lane PROMPT template, RULES and the land batch (lead's files).
- Known limits (documented): inherited tests count only if the base changed; `partial` classes by their test-holding
  parts only.
