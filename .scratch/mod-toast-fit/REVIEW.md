land with follow-ups
reviewed head b79417bd8

# Review of B379 mod-toast-fit (glm-5.4, medium)

The lane's ready head was 709fcd223; `ffxu-dev` was merged into it (75b26fefb, no conflicts). The review then added
three product fixes with their tests, a docs line and one self-test log line. Verdict: land with follow-ups: nothing
left blocks the land, and the follow-ups below are cosmetic or older than the lane.

## Findings

### 2. Every path: one place, no bypass

- Only `ModHost.Toast(m, row, error, whole)` calls `_services.Toast`; only `ModRuntime.Toast` adds a row to the feed.
- Its six callers: a mod's own toast (`ffxu.ui.toast`), a stopped mod, a refused clip, a refused cheat, and a cheat's
  two answers (granted, refused).
- Grepped `Toast(`, `ShowToast`, `Pickups.Add`, `PickupToasts` over `Runtime/`: no other mod-reachable way onto the
  feed. `SphereGridView.ShowToast` and `LookToast` are FFXU's own (F7, the look switch), not Lua-reachable.
- No bypass found.

### 3. The cut

Checked in `ModdingToastFitTests.cs` against the feed's own font (SDF Lato 19 px, `ffxu.uss`, regular and bold):

- Right: the cut ends at a word's end unless one word is wider than the row; "…" is counted in the width; empty and
  whitespace-only text shows "…"; a long text is cut; CJK without spaces is cut at the row; `<` `>` and what looks
  like a tag are drawn as written (`enableRichText = false` is pinned at its source); a name wider than the row is cut
  and what it said still follows it.
- Wrong, fixed (each below): the bold table was under on a space and on `\`, and about a tenth over on letters; a
  toast that began with a line break drew an empty row; `Clip` could leave half a sign.
- UI scale: measured at scale 1 only (the tests, and the live runs at 1280x720; the Mods UI run logged uiScale=1).
  Not checked at another scale. The host counts against the row's own 380-unit limit, which should stretch with the
  panel; that is an expectation, not a measurement.

### 4. The three changed pins in other lanes' tests

All three are the intended new text, not a loosened check:

- `ModdingTests` "toast ok": `Mod ok: grant AP Tidus S.Lv 3 → 5…` (computed by hand from the regular table: the
  whole sentence is over the row, the cut is at the last word that fits).
- `ModdingTests` "toast edge": `Mod edge: Power Sphere →99 (+97),…`, still `EqualTo`, and tighter than before.
- `ModdingApi16Tests` "toast grant-ap": `Grant AP &…: not in battle (results pay AP)`.
- `ModdingApi12Tests` "Api6" used to look for the clip's reason inside the toast, which can no longer hold it; it now
  checks `host.ToastWhole("bad")` holds the reason. The log still gets the whole reason (it is written before the cut).
- The Esc › Mods note: new test `TheEscModsNoteShowsTheWholeToastWhileTheMenuIsUp` builds `ModRuntime` and `Ui`,
  opens the pause menu, raises a toast and checks `ModActions.Note` equals the whole text while the menu blocks.

### 5. Red first

- `red.xml`: ffxu-dev's `ModHost.cs`, `ModHost.Api12.cs` and `ModRuntime.cs` put back in a scratch commit on the
  review's head, with the review's tests: 289 tests, 261 passed, 27 failed (the lane's 5 tests, the tests of the
  three changed pins, and the review's). Scratch commit 3b8ca6dea was dropped again (`git reset --hard c51508b63`).
- `diag1.xml`: the review's tests on the merged lane head before any fix: 188 tests, 6 failed.

## Fixes (each with the test that fails before it)

- 9c08ccc13 bold toast widths are each letter's own. B370's class table (wide capital, narrow lower case) was 0.72
  px under on a space and 2.65 px under on `\` (a bold toast of many backslashes that fit by count drew 400 px) and
  about a tenth over on letters (an error row was cut where 50 px were spare). Now a per-glyph table measured from
  the feed's bold font, rounded up to a quarter pixel; B370's pins hold unchanged.
  Test: `TheHostsBoldToastWidthMatchesWhatTheFeedDraws` (was `TheHostsBoldToastWidthIsNeverUnderWhatTheFeedDraws`
  in `diag1.xml`).
- bbca4bfd9 a toast that begins with a line break shows its words. A row draws a text's first line only, so "\nword"
  drew an empty row and was cut to a bare "…". Leading line breaks are now dropped before the cut.
  Test: `AToastThatBeginsWithALineBreakShowsItsWordsNotAnEmptyRow`.
- a868d90e7 what is kept of a toast never halves a sign. `Clip` (the 120-sign limit) cut at a fixed index and could
  leave a lone low surrogate. Test: `WhatIsKeptOfAToastNeverEndsBetweenTheHalvesOfASign`.
- c51508b63 the review's other tests: `ACutToastFitsTheRowAsItsFontDrawsItWhateverItsLetters` (240 words of random
  letters, regular and bold, each cut row fits as drawn), `ANameWiderThanTheRowIsCutAndWhatItSaidShowsAfterIt`,
  `TagsInAToastAreDrawnAsWrittenAndTheRowStillFits`, and the Mods note test.
- 96e4e2ef3 `docs/modding.md`: a row is one line; the note shows the whole text.
- b79417bd8 the `--selftest-mod-actions` self-test logs every toast row with its drawn width (self-test code only).

The test commit comes after the three fixes in history. The red proof is the order the runs were made in: `diag1.xml`
ran the review's tests against the unfixed runtime, then `red.xml` ran the same tests against ffxu-dev's runtime.

## Checks

- `tools/unity.sh check` on b79417bd8: "FFXU compile ok" (`review/check2.log`).
- `tools/unity.sh test EditMode "Modding|Toast|Pickup|Cheat|Primer|ModsUi|Anim"` on b79417bd8: 289 tests, 288 passed,
  0 failed, 1 skipped (the primer scan's timing: no saves folder). `review/green3.xml`.
- Failed first: `review/red.xml` 289/261/27 on ffxu-dev's runtime; `review/diag1.xml` 188/182/6 on the merged lane
  head.
- Full EditMode once, by accident (a `test` call without a filter) at the merge 75b26fefb: 4378 tests, 4338 passed,
  1 failed, 39 skipped. The one failure is `NativeExportsTests`: this worktree's installed plug-in was older than the
  merged `ffxu-dev` (it lacked `ffxu_battle_gil_input`). Not this lane's; the plug-in was rebuilt after
  (`review/full-merge.xml`, `review/native-build.log`).
- `check-privacy`: clean before each commit.
- Live, because product code changed: native rebuilt (`tools/native.sh build linux`, `install-unity linux`), player
  built from b79417bd8, both hidden on x-left at 1280x720 with developer saves only
  (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mod-toast-fit-review`, since removed):
  - `--selftest-mod-actions --devsave=1 --mods --assume-focus`: PASS. Drawn rows as logged:
    `Grant AP & Spheres: cheats are off` 327.5 px (bold, a refusal);
    `Grant AP &…: grant AP Tidus S.Lv 0 → 1…` 341.3 px (regular, a grant that went through). Both under 380.
  - `--selftest-mods-ui --devsave=7 --mods --assume-focus`: PASS (all Settings pages, Mods cards, keyboard and pad).
  - `review/live-20261215-154313-3637263.lines`, `review/live-20261215-154440-3675669.lines`.
- Not checked: another UI scale live; the pictures (I cannot read images).

## Follow-ups (not fixed)

1. A sign outside ASCII (the arrow in "S.Lv 0 → 1", an accented letter) counts as 21.25 px, about twice what the
   arrow draws. So the live grant row ends at "→ 1…" with 35 of the row's 376 px spare, where "(+5" would have fit
   (about 33 px plus a space). Safe, but early.
2. A toast whose first line fits is shown without "…" even when more lines follow; a reader cannot tell.
3. A refused clip's row reads "Mod X: ffxu.anim.override: ffxu.anim.override: motion…": the mod's name twice.
4. A refused cheat's Mods note shows the cut row, not the whole reason (as before B379). The whole reason is in the
   log and in `LastRefusal`. Only a mod's own toast keeps `ToastWhole`.
5. A tab counts 29.5 px and draws 27.5 px (the implementer's note; unchanged).
6. `docs/modding.md` has three lines over 120 characters that predate this lane.
7. The three fix commits and the test commit were made in one sitting and compiled together, not one by one; the
   final state is what the checks above ran on.

## Leftovers

- `.scratch/mod-toast-fit/review/`: logs, result XMLs, the final copies of the three source files and
  `versions/` (intermediate copies of the test file).
- `.scratch/mod-toast-fit/`: the implementer's `runs/`, `tools/` and glyph lists, untouched.
- x-left: both folders this review made (`mod-toast-fit-review`, and the `mod-toast-fit` player) are removed.
  x-boss: nothing was run there.
