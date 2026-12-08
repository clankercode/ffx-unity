# B144 text-wrap: the bug report box wraps its words (small task)

Owner change (2026-12-08 17:2x): "bug report should word wrap." In `docs/lanes/BACKLOG.md`.

## What is known

- The box is a multiline `TextField` built in `Debug/BugReports.cs:853` (`pc-report-input`, height 116), styled by
  `.pc-report-input .unity-base-text-field__input` in `UI/Resources/pc-menu.uss`. Nothing sets `white-space`, so a
  long line runs on past the right edge.
- Same class: every multiline text field FFXU makes. Today that is also the text editor's `l-text` field
  (`Debug/Editors/TextEditorView.cs:477`). Lua-built text inputs, if any, count too.
- The bug report has a self-test: `--selftest-bug-report [--bug-report-text=...]` (`BugReports.cs:1191`).

## Do

1. Make multiline FFXU text fields wrap at word boundaries (USS on the shared input class, or one helper every
   multiline field goes through), with a vertical scroll bar when the text is taller than the box. Typing,
   the caret, selection, paste and Enter for a new line still work; a long word with no spaces breaks rather than
   overflowing.
2. Prove it: `--selftest-bug-report` with a long `--bug-report-text` (several sentences and one 80-character word)
   on x-boss hidden, one picture of the box before and after (copied under `.scratch/text-wrap/`), and one of the
   text editor field. `tools/unity.sh check` and `tools/unity.sh test EditMode "BugReport|TextEditor"`.

## When done

`.scratch/text-wrap/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the fix, the fields it covers,
pictures, files changed, tests run.
