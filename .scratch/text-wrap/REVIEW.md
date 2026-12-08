review text-wrap: land with follow-ups
379db79d

# B144 text-wrap review (Opus, medium)

I reviewed lane code b58e59d3 and the ffxu-dev merge 21625f14. Afterwards I merged ffxu-dev again (b2d87ec4, docs only)
in f84db8cf.

## Findings and fixes

1. **Fixed, 379db79d** (`UiTextFields.cs`): `ConfigureMultiline` used `field.Q<TextElement>()`. On a labelled
   `TextField` that finds the Label, because it comes first in the tree. The typed text kept Unity's `nowrap`, and the
   label got `white-space: normal` and `min-width: 0`. The helper now looks for the TextElement inside the input, and a
   new test (`ConfigureMultilineWrapsTheInputTextNotTheLabel`) covers it. The three fields in use today have no label,
   so nothing visible changes. The fix matters for the next caller.
2. **Fixed, same commit** (`BugReportTests.cs`): the census regex `\bmultiline\s*=` missed `multiline: true` passed as
   a named argument. It is now `[=:]`.
3. **Checked, no change needed:**
   - The helper registers no callbacks, so calling it twice is harmless.
   - Every reach into Unity's tree is null-checked, and a missing part is skipped.
   - It works before the field is attached to a panel: inline styles are kept, and Unity builds the inner ScrollView
     when `verticalScrollerVisibility` is set. The test asserts this on a field with no panel.
   - Single-line fields are untouched: `StyleTextField` only calls the helper when `tf.multiline`, and the test checks
     a search box and a `text` FieldRow.
   - `BoxKeys` is unchanged: Ctrl+Enter saves, plain Enter types a new line, Esc cancels.
   - The B111/B135 hidden-field focus rules don't depend on the tree change: `IsTextInput` walks up to the `TextField`.
   - The self-test now takes its picture after setting the text, which is correct.
4. **Lua:** there is no text-input widget (`ModItemKind` = Text, Row, Bar, Image, Button, List, Space).

## Checks

- `tools/unity.sh check`: FFXU compile ok, both before and after the fix.
- `tools/unity.sh test EditMode "BugReport|TextEditor|Editor|PcMenu"`: 57/57 before, 58/58 after (+1 new test).
- Player build linux64: Succeeded (0 errors), at da8ed9a5 and again at 379db79d.
- x-boss hidden `--devsave=7 --selftest-bug-report` with a long text (sentences plus an 80-character word): PASS at
  1280x720 and at 1920x1080, and again at 1280x720 after the fix. log-scan ok, 0 exceptions. No frame over 20 ms of
  work.
  - Main thread, from the key to the toast: mean 3.47 ms, p95 5.11, p99 8.38 at 720p; mean 3.09, p95 4.44, p99 6.74
    at 1080p.
  - That is in line with B129's 3.4 / p99 9.2 ms, so wrapping adds no visible cost.
  - The text saved in report.md is complete.
- x-boss hidden `--selftest-kernel-text-editor=edit`: PASS (4 Keepa lines edited and shown in game, Potion power
  saved).
- Looks (pictures in `.scratch/text-wrap/review/`):
  - Bug report: words wrap, the long word breaks inside the box, and the thin teal scrollbar sits on the right at both
    sizes.
  - Text editor: `l-text` rows grow with their lines.
  - Kernel editor: the Description textarea is fine.
- I checked typing (caret, up/down across wrapped lines, paste, Backspace at a wrap point, scroll to the caret) by
  reading the code only. No live keystroke test: these are Unity's own TextField behaviours in a vertical ScrollView,
  and the lane didn't change key handling.

## Owner check

"Bug report box wraps": open the bug report (its key), paste or type a long paragraph with a very long word in it.
- The text wraps at word boundaries, and the long word breaks inside the box.
- A thin teal scrollbar appears once the text is taller than the box, and the box follows the caret as you type past
  the bottom.
- Plain Enter makes a new line, and Ctrl+Enter saves.

Same in the F12 Text editor: a long line wraps inside its box.

## Follow-ups

- The census misses a positional `new TextField(label, maxLength, multiline: ..., ...)` call, or one with a
  literal `true`. That's acceptable for a source scan; a runtime census over panels would be stronger.
- The Classic look has no separate panel styling to check; the scrollbar colours come from the one FFXU palette.
