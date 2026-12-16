land with follow-ups
reviewed head b139223ee

# B465 plain-label-key-icons: review (Opus, high)

The lane reported ready at 5cbfbe3d7. Review fixes are three commits on top. Each adds a test that failed first.

## Findings

1. **The registry dropped held texts' keys (fixed, 27fb5e528).** `KeyRunText.Remember` cleared the whole dictionary
   once it reached 1024 keyed texts. UiText caches (`_kernelHelp` and the others) clean each text once per
   language/device and then reuse the cleaned string. After 1024 other keyed texts had gone through, those cached
   help lines lost their key spans and showed `[X]` until the next language or device switch. The fix uses two
   generations: when the new one fills, the old one is dropped and they swap. A hit in the old generation is
   promoted. The bound is now 2 × 1024 entries, and anything read within the last 1024 keyed texts keeps its keys.
   Test: `AHeldTextKeepsItsKeysAfterManyOtherTextsWereRead`.
2. **`Remember` allocated on every repeat (fixed, 27fb5e528).** `MessageView.Render` cleans on every update, and
   each call copied the span list (`ToArray`) even when the text was already known. That was 8 allocations in 8
   calls. It now compares against the stored spans first and returns with 0 allocations, which keeps B403's 0
   allocs/update. Test: `RememberingATextAgainAllocatesNothing`.
3. **A content-wide label broke into one word per line (fixed, 11f702f59).** `KeyRunLabel.Layout` always wrapped
   to the resolved width. A label sized to its own content (no fixed width, as in a row of chips) measured at its
   text's width, and float error made the wrap push the last word down, which repeated each layout. It now wraps
   only when the measured line is wider than the box (with a +0.5 px tolerance). Test:
   `ALabelAsWideAsItsTextKeepsItsLine`.
4. **A colon or full stop touched the badge (fixed, b139223ee; the report's follow-up 1).** "V: Display Status"
   and "Press [X]." put the mark against the badge's right edge, in both plain labels and B403 message windows. The
   fix is one shared tweak, `KeyRunText.HugsKey` (`: . , ; ! ?`): `KeyRunText.Rich` and `MessageView.Markup.Glyph`
   both add a thin space (U+2009) between a key run and that mark. B403's test
   `TwoKeysWrittenOneAfterTheOther…` pinned the old output, so its expectation now ends `Thin + "."` (an intended
   change). `KeyHintRows` parses the raw text and is unaffected. Test:
   `APunctuationMarkAfterAKeyKeepsClearOfItsBadge`.

## Checked, no change needed

- **Hot `Ui.Text` hook:** text without keys takes the old path (`KeyRunLabel.Show`: an `IndexOf('[')` scan and a
  class test, then a `KeysOf` miss for bracket text). There are no children, no style or layout change, and no
  allocation. A repeat of the same keyed text in the same look returns at once. A label that goes from keyed to
  plain is fully reset (`Detach`): the old `generateVisualContent` is restored, the geometry callback is
  unregistered, the class is removed, `enableRichText` is restored, and the label is repainted. Only `{0b:xx}` codes recorded by `MessageView.Clean` become badges. FFXU's own `[Esc]`/`[F7]` text and
  mod text with `[` are never in the registry, so they stay text. The live Esc menu run confirms this: the key row
  is FFXU's own chips in both looks, with no badges added.
- **Registry keying:** keyed by the cleaned string, plus its trimmed form when trimming changes it. Two different
  raw texts that clean to the same string carry the same key spans, because the spans are positions in the cleaned
  text. A language switch gives new strings and so new entries, and the old ones age out by generation.
- **Lock:** kept. Every caller (MessageView, UiText caches, `Ui.Text`) runs on the main thread, so the lock is never
  contended and an uncontended lock is cheap. It guards against a future worker-thread `Clean`, which costs little.
- **B403 MessageView:** same badges, same wrap (shared `Wrap`/`Place`), 0 allocs/update kept (finding 2).
- **Look and device:** `Show` compares the look on every set and rebuilds only when it changed, so nothing is
  rebuilt per frame. A device switch re-cleans the cached texts, which gives a new string and a new layout. The
  battle help line is re-set on F7 through the existing `_lookRevision` path. Classic badges stay square and Remastered badges stay rounded (live
  pictures below).

## Checks

- `tools/unity.sh check`: FFXU compile ok (exit 0). The player build succeeded
  (`.scratch/plain-label-key-icons/review-build.log`).
- `tools/unity.sh test EditMode "KeyRunLabel|KeyRunText|KeyHint|ButtonPrompt|BattleMenu|MessageView|FoldMark|ModActions|UiOrderTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests"`:
  149/149, exit 0 on b139223ee. Fail-first on the lane head with the new tests: 4 failures; after 27fb5e528, 2;
  after 11f702f59 and b139223ee, 0 (plus the one intended B403 expectation change).
- Live x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/plain-label-key-icons-review`, developer saves only):
  - `--selftest-button-prompt --prompt-help` passed, 6 pictures (Remastered/Classic × keyboard/PlayStation/Xbox).
    I read 4 at 4× zoom: "Press [C] at the right time!", "[V]: Display Status", and the same with ○/△ and B/Y.
    There is a visible gap before the colon, badges sit on the text line, Classic is square and Remastered is
    rounded.
  - In-game screen the lane did not shoot: `--selftest-esc-shell --devsave=7 --mods` passed (17 pictures, 0 layout
    faults, 0 exceptions). I read Home in Remastered and Classic: FFXU's own Esc/↑↓/Enter key row is unchanged,
    with no stray badges.
- No sweep (no world drawing changed).

## Follow-ups

1. (Report's follow-up 1, colon touches the badge) fixed here by b139223ee for both paths.
2. (Report's follow-up 2) A label that sets `.text` directly instead of calling `Ui.Text` would still show `[X]`.
   The census found no game-text label that does this, so no change was made.
3. A label set once and never set again (no further `Ui.Text` call) does not repaint its badges on F7 or a device
   switch until its view sets it again. Battle help refreshes through `_lookRevision`. A cheap fix is a static
   look/device revision that `KeyRunLabel` checks in its paint callback (MarkDirtyRepaint on change), which keeps it
   off the per-frame path. This is low priority: most help lines are re-set on cursor moves.

## Owner check

Help lines show key badges, not `[X]`: battle Trigger/Reels help ("Press ○ at the right time!") and the menu's
"△: Display Status". Check both looks (F7) and a pad. The badge sits on the text line, follows the device, and the
colon or full stop after it has a small gap. Classic badges are square and Remastered badges are rounded. FFXU's
own Esc menu key row should look as before.
