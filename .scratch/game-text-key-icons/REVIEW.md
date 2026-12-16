land with follow-ups
reviewed head e96323737

# B403 game-text-key-icons: lead review

Reviewer: the lead (Opus at its cap, GLM paused). One finding, fixed here. ffxu-dev merged (comment-only conflicts in
`MessageView.cs` with B435's 120-column rewrap, taken from ffxu-dev).

## Findings
- **Key badges placed on every game update (fixed, `f34b2c33e`).** `MessageView.Render` runs at every game update and,
  for a window with key runs, `SyncRuns` → `PlaceRuns` measured the text again each time (`MeasureTextSize` and
  `Substring` allocate). Now `PlaceRuns` keeps what the badges were placed from (text, content width, left, up, the
  font's points-per-pixel, pitch, ascent, stroke, size, font) and only re-applies the pitched padding when none of
  them changed; `HideRuns` clears it so the next show places them again. New test
  `AShownTextWithKeysAllocatesNothingOnceItsBadgesArePlaced`: a second sync with nothing changed allocates nothing
  and leaves the badges where they were. Without the fix it fails (`Expected: 0, But was: 4`).
- **The design is sound.** One decode for messages, choices, tutorials and blitzball help (`MessageView.Rich`), a glyph
  run of no-break space + coloured bold label + no-break space with a badge `VisualElement` behind it; a single key
  with its words keeps lane B361's key block. `KeyRunText.Find` fills a reused list and does not allocate.
- **Stills read by the lead:** `bltz02-rem-100-keyboard`, `bvyt11-rem-100-keyboard`, `manual-rem-100-playstation`,
  `ppitch-085-xbox`: a badge on the baseline, no grey box, words beside it.
- **The two late owner texts** (bvyt11 "C: Confirm direction", bltz02 "Press C to select.") are message windows that
  go through `MessageView.Rich` (`Ui.cs:1777`), not plain labels, so this lane covers them (`caaf7419a` pins one badge
  each).

## Checks
- Before the merge, on `f34b2c33e`'s tree: `tools/unity.sh check` compile ok; EditMode
  `MessageView|KeyHint|ButtonGlyph|Text|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
  257 run, 256 passed, 0 failed, 1 skipped (the known `TextEditorTests` one) (`.scratch/unity-EditMode.EwMzFShe.xml`).
- Fail-first: the new test alone on the lane's `MessageView.cs`: 1 run, 1 failed (`.scratch/unity-EditMode.8LvFTwxI.xml`).
- After the merge (`e96323737`): `tools/unity.sh check` compile ok; the same filter plus `TextCoreTestFontsTests`: 269 run,
  268 passed, 0 failed, 1 skipped (`.scratch/unity-EditMode.mX4mzGiM.xml`).

## Follow-ups
- B465: plain labels (battle and kernel help, `MessageView.Clean`) still show `[X]`.
- No still from a real game screen: the lane's 55 runs inject the game's exact text into the button-prompt check's
  window at the title. The owner check covers the real screens.
- `PlaceRuns` still runs `KeyRunText.Find` and the ink loop before its skip check; neither allocates (the test shows
  0), but they could move after it if the per-update time ever shows up.
- `<pos>` and `<line-height>` take screen pixels (lane B167's `Markup.Points`); the subtitle hold changed shared code
  (`MessageView.Place`).

## Owner check
Play with a keyboard, then an Xbox and a PlayStation pad, at Interface scale 100 % and 150 %. Wherever a game message,
choice, tutorial or blitzball help names a button (the Via Purifico "C: Confirm direction" hint, the blitzball
"Press C to select.", the Djose/Macalania tutorials, the warp list), the button is a small key badge in your device's
label and the look's key colour, sitting on the words' baseline, with no grey box and no square brackets. Battle and
menu help lines still show `[X]` (B465).
