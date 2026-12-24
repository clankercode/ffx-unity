land
Reviewed at 26d53b48a (Opus 5.6 xhigh independent review 2)

**0 blockers, 0 majors, 4 minors.** All 12 findings of review 1 are fixed and tested. The four new minors do not block
landing, because nothing calls this code yet. Fix them in the lane that connects it: two are gaps in the hand-off notes,
two are small faults in the schema check.

Paths: `M/` is `unity/FFXUnity/Assets/FFXU/Runtime/Modding/`, `UI/` is `unity/FFXUnity/Assets/FFXU/Runtime/UI/`.

How things were established:

- **test**: covered by a test in the run below, whose assertions I read.
- **probe**: I ran it against the lane's built DLLs, from a scratch program I have since deleted.
- **traced**: read through the code, not run.

## The 12 findings of review 1

| # | Was | Now | Fix, and what shows it | Evidence |
|---|---|---|---|---|
| 1 | Major | Fixed | `text_input` takes `width`, 0 to 1024, the range the host uses. The field list and the every-field test have it | test, probe |
| 2 | Major | Fixed | `Tick` returns the focus to the marked button, except under the bug report. `REPORT.md` names all four readers | test, traced |
| 3 | Minor | Fixed | Five flags at most, ASCII digits, a digit after the point. Accepted formats are run through MoonSharp | test, probe |
| 4 | Minor | Fixed | NaN, infinite limits and empty `options` are errors. An unknown pick is logged once per item. See N3, N4 | test, probe |
| 5 | Minor | Fixed | `selected`, and `collapsed` on a labelled section, need an `id`. An unlabelled section does not | test, probe |
| 6 | Minor | Fixed | Cut rows are logged once per item and counted in `Cut`. Chips, columns and cells are logged too | test, probe |
| 7 | Minor | Fixed | Parsed keys are compared, so `Space`/`space` and `1`/`Digit1` clash. `Escape` is refused in any case | test |
| 8 | Minor | Fixed | The title is checked as it will be drawn, in `CheckQuestion` and again in `Ask` | test |
| 9 | Minor | Fixed | Up/Down, d-pad and both sticks scroll, and repeat while held. The last line comes into view | test |
| 10 | Minor | Fixed | A call costs 1 + length/8 steps, refused or not. One copy per press; nested handlers share it | test |
| 11 | Minor | Fixed | Tags, fillers, selectors and format marks are dropped. See "Invisible characters" | test, probe |
| 12 | Minor | Fixed | `chart` is an unknown kind, and the error lists the real ones | test, probe |

**Are the tests real?** The lane's own red run has the final tests on the old code: 60 failed, 193 passed. I read its
verdict file and did not repeat the run. The failures I read are the old faults, for example 2,022 copies where 1 is
expected. The fix diff skips no test. It replaces two: the one for the `chart` alias, and the one that said cut rows go
unreported.

**On #2:** the tests use a stand-in text field. No test runs the real password screen with `ModWindows`.

## New findings

### N1. Minor: the pad also works the mod window under the box

- **Where:** `M/ModWindows.cs:2396` (`GamepadScroll`), missing from item 3 of the hand-off in `REPORT.md`.
- **What:** it reads the right stick, L2 and R2 through `ScreenPad()`, which does not look at `Captured`. The box holds the
  input but does not hide mod windows (`BaseWindowsHidden`, `M/ModRuntime.cs:1758`).
- **Effect:** the right stick, which scrolls the question since fix 9, also scrolls the window underneath. L2 folds that
  window and calls the mod's `on_fold`.
- **Fix:** skip `GamepadScroll` while `HasKeys`, and add it to the list.
- **Evidence:** traced.

`AirshipMap/Look/AirshipUiScreen.cs` and `AirshipMap/AirshipMapView.cs` read the same way. I did not check whether a mod
window can be up on those screens. The connecting lane should go through every caller of `ScreenKeyboard()` and `ScreenPad()`.

### N2. Minor: after an answer, the password field no longer has the keyboard

- **Where:** `M/ModUiConfirm.cs:353-364` (`Close`), with `M/ModWindows.cs:162-170`.
- **What:** the box now takes the focus from the password field, and `Close` leaves it with nothing. `ReturnNameEntryKeys`
  gives it back only after a mod's own text field had it.
- **Effect:** on the password screen, typing does nothing until the player clicks the field.
- **Fix:** in the connecting lane, pass `HasKeys` into `NameEntryView.Tick` as `blockedByPause`, which restores the focus
  when it ends. An early return would not. Refusing `confirm` during name entry also avoids it. Say so in the hand-off.
- **Evidence:** traced.

### N3. Minor: a tab without an id gets a false warning

- **Where:** `M/ModUiSchema.cs`, `CheckPick`.
- **What:** the host gives such a tab its number as its id (`M/ModHost.Api28.cs:557`), and `on_click` hands that back. The
  check knows only ids that were written.
- **Effect:** `{ 'tabs', { { label = 'A' }, { label = 'B' } }, id = 't', selected = '2' }` logs `there is no tab '2'`.
- **Fix:** count a tab's number as its id when it has none, or require an id on tabs when `selected` is used.
- **Evidence:** probe.

### N4. Minor: a number whose `min` equals its `max` is now an error

- **Where:** `M/ModUiSchema.cs`, `CheckNumber` (`min.Number >= max.Number`).
- **What:** the old code allowed it. Review 1 asked only for finite limits.
- **Effect:** a range worked out while playing, such as "1 to the number you own", fails when the player owns one. The whole
  window is then refused, not just that item.
- **Fix:** refuse only `min > max`, and let the view draw a fixed value.
- **Evidence:** probe.

## Invisible characters

Ten ordinary samples (Latin, Japanese, Korean, Cyrillic, Hebrew, Arabic, Thai, Hindi, punctuation, tabs and lines) came
through unchanged. So did 16 emoji sequences, and Persian and Sinhala words with joiners. Not counted as findings:

- The flags of England, Scotland and Wales are written with tag characters, so they become a plain black flag. That follows
  from dropping the tag block, as review 1 asked.
- Mongolian variation selectors, and a joiner at the end of a word, are dropped. The letters stay.
- Against Unicode 16 data, every format character (category Cf) is dropped except 13 Arabic, Syriac and Kaithi signs, which
  are visible.

## Checks run

| Check | Result |
|---|---|
| `git status --short`, before and after | clean, HEAD `26d53b48a` |
| `python3 -I tools/check-privacy.py` | `privacy: clean`, exit 0 |
| `python3 -I tools/check-test-filter.py --repo ... "<4 classes>"` | selects all 4, exit 0 |
| `tools/unity.sh test EditMode "<the 15-part filter>"` | exit 0: **348 passed, 0 failed, 0 skipped** |
| Lane classes in that run | theme 23, schema 173, confirm 58, clipboard 22 (276 in all) |
| `git diff --name-status b6c9a09ec..26d53b48a` | 19 added, 0 modified |
| `git merge-tree` with ffxu-dev `853053734` | exit 0, no conflict |
| `git merge-tree` with lane/mod-ui-repairs `f528aaaa5` | exit 0, no conflict |
| `.meta` files | 9 of 9 present; each GUID is used once here and not at all on ffxu-dev |
| `git diff --check b6c9a09ec..26d53b48a` | clean |

Test results: `.scratch/unity-EditMode.hK7vmL7q.xml`.

**Not run:** a player, IL2CPP, the whole suite, each fix commit by itself, and any look at the box or the theme on a screen.
