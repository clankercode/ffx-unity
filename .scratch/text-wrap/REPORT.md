ready 21625f14

# B144 text-wrap

**Cause.** Unity's default runtime theme sets `white-space: nowrap` on `.unity-base-text-field__input`, so multiline `TextField`s ran past the right edge instead of wrapping (even when `whiteSpace = Normal` was set on the outer `TextField`, as in `TextEditorView`). Setting `verticalScrollerVisibility = ScrollerVisibility.Auto` also swaps the input class from `--multiline` to `--multiline--scroll-view` and chooses `ScrollViewMode.Vertical` only when the input element's computed `white-space` is `normal`/`pre-wrap`.

**Fix.**
- Added `UiTextFields.ConfigureMultiline(TextField)` (`Runtime/UI/UiTextFields.cs`): sets `multiline = true`, `verticalScrollerVisibility = ScrollerVisibility.Auto`, `WhiteSpace.Normal` on the field, its `.unity-base-text-field__input` container, and its inner `TextElement`, switches the internal `ScrollView` to `ScrollViewMode.Vertical` (no horizontal scrollbar), and clamps `minWidth = 0` along the chain so long unbroken words wrap inside the box instead of stretching flex ancestors.
- Added shared rules in `ffxu.uss` covering both `.unity-base-text-field__input--multiline` and `.unity-base-text-field__input--multiline--scroll-view` (wrapping plus FFXU's thin dark-teal vertical scrollbar styling) and `white-space: normal;` on `.pc-report-input .unity-base-text-field__input` in `pc-menu.uss`.
- Wired `BugReports` (`pc-report-input`, fixed height 116) and `EditorUi.StyleTextField` (covering `TextEditorView`'s `l-text` and `EditorUi.FieldRow`'s `textarea` fields, capped at `maxHeight = 160`, with `minWidth = 0` on flex columns).
- Fixed `BugReports.SelfTestOpen` to capture `bug-report-box-<when>.png` after setting `_testText` rather than before.

**Fields covered (3 runtime multiline inputs; 0 Lua text inputs today).**
1. `BugReports.cs` (`pc-report-input`)
2. `TextEditorView.cs` (`l-text`)
3. `EditorUi.cs` (`FieldRow` `kind == "textarea"`, used by Kernel Tables item/ability descriptions and Enemy Editor scan text)

Any future multiline `TextField` under `Ui.OverlayRoot` (C# or Lua) also inherits wrapping and scrollbar styling from `ffxu.uss`; an EditMode census test (`EveryRuntimeMultilineTextFieldUsesSharedHelper`) guards C# callers.

**Pictures** (`.scratch/text-wrap/`, x-boss hidden, 1280x720 Vulkan, never committed):
- `bug-report-before.png`: single line clipped off the right edge, no scrollbar.
- `bug-report-after.png`: sentences wrap at word boundaries, the 80-character unbroken token breaks cleanly across lines without horizontal overflow, and the vertical scrollbar appears on the right.
- `text-editor-after.png`: `TextEditorView` (`l-text`, `bsil0000` Keepa lines) expanding naturally with wrapped lines.
- `kernel-editor-after.png`: `KernelEditorView` Potion `Description` (`textarea`) clean.

**Files.** `UiTextFields.cs` (+`.meta`), `ffxu.uss`, `pc-menu.uss`, `BugReports.cs`, `EditorUi.cs`, `TextEditorView.cs`, `BugReportTests.cs` (+`.meta`).

**Tests.**
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "BugReport|TextEditor"` (with `FFX_GAME_DIR`, post-merge): 13/13 passed, 0 failed, 0 skipped.
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- x-boss hidden `--devsave=7 --language=en --mute --selftest-bug-report` (multi-sentence text + 80-char token): `PASS`, `log-scan: ok`.
- x-boss hidden `--devsave=7 --language=en --mute --selftest-kernel-text-editor=edit`: `PASS`, `log-scan: ok`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

**Lua.** No Lua API changes needed: `ModItemKind` has no text input widget today, and `ffxu.uss` applies automatically if one is added.

**Leftovers.** `.scratch/text-wrap/` keeps `PROMPT.md`, `REPORT.md`, and the four cited PNGs (`bug-report-before.png`, `bug-report-after.png`, `text-editor-after.png`, `kernel-editor-after.png`). Both `x-left` and `x-boss` run folders cleaned with `clean --all`.
